import {useCallback, useEffect, useEffectEvent, useMemo, useRef, useState} from 'react';
import type {Dayjs} from 'dayjs';
import type {DispatchJob} from '../../../types/dispatchJob';
import type {Agent} from '../../../types/agent';
import type {
    AirlineSuggestion,
    AirportSuggestion,
    FlightViewModel,
} from '../../../types/nationwideJobs';
import {nationwideApi} from '../../../api/nationwideApi';
import {formatDateForApiWithTzs} from '../../../utils/dateUtils';
import {filterFlights} from '../lib/flightFormatting';
import {deriveWidgetUiState} from '../lib/widgetUiState';
import {
    MINIMUM_LAYOVER_MINUTES,
    flightResultMessage,
    flightSearchErrorMessage,
    flightSearchGuard,
    nextDayDeparture,
    resolveDepartureDate,
} from '../lib/flightSearch';

export interface UseFlightAgentWidgetOptions {
    /**
     * The job the widget is showing. Distinct from the page's selected job:
     * switching the related-job tab retargets the widget without changing the
     * page selection (V1 `flightAgentWidgetJob`).
     */
    job?: DispatchJob;
    /** Page timezone, the last resort for the search start date. */
    timeZone: string;
    onWarning: (message: string) => void;
}

/**
 * Flight and agent state for the Nationwide widget.
 *
 * Owns the IO; every decision — may a search run, which date it starts from,
 * what the operator is told, which empty state shows — comes from the shared
 * `lib/flightSearch` and `lib/widgetUiState` modules that the AngularJS
 * controller also uses.
 */
export function useFlightAgentWidget({job, timeZone, onWarning}: UseFlightAgentWidgetOptions) {
    const [flightOptions, setFlightOptions] = useState<FlightViewModel[]>([]);
    const [flightMessage, setFlightMessage] = useState<string | undefined>();
    const [flightsLoading, setFlightsLoading] = useState(false);
    const [flightSearchText, setFlightSearchText] = useState('');

    const [agentOptions, setAgentOptions] = useState<Agent[]>([]);
    const [agentMessage, setAgentMessage] = useState<string | undefined>();
    const [agentsLoading, setAgentsLoading] = useState(false);

    const [activeAirlineOptions, setActiveAirlineOptions] = useState<AirlineSuggestion[]>([]);
    const [selectedAirline, setSelectedAirline] = useState<AirlineSuggestion | undefined>();
    const [includeNearbyAirports, setIncludeNearbyAirports] = useState(false);

    const [outboundAirportOptions, setOutboundAirportOptions] = useState<AirportSuggestion[]>([]);
    const [inboundAirportOptions, setInboundAirportOptions] = useState<AirportSuggestion[]>([]);
    const [selectedOutboundAirport, setSelectedOutboundAirport] = useState<AirportSuggestion | undefined>();
    const [selectedInboundAirport, setSelectedInboundAirport] = useState<AirportSuggestion | undefined>();

    /** Paging cursor from the previous search; drives "next day". */
    const lastDepartureTimeRef = useRef<Dayjs | undefined>(undefined);
    /**
     * Latest search wins: a newer search (another job, airport or airline) supersedes one still in
     * flight instead of being dropped, and the stale response is ignored.
     */
    const searchSeqRef = useRef(0);
    /** Ignores results for a job the operator has already navigated away from. */
    const jobIdRef = useRef<number | undefined>(job?.id);
    jobIdRef.current = job?.id;

    const isAgentJob = !!job?.isAgentJob;

    // Airlines are tenant-wide, so they load once rather than per job.
    useEffect(() => {
        let cancelled = false;
        nationwideApi.getActiveAirlines()
            .then(airlines => { if (!cancelled) setActiveAirlineOptions(airlines); })
            .catch(() => { /* the filter simply stays empty */ });
        return () => { cancelled = true; };
    }, []);

    const runFlightSearch = useCallback(async () => {
        const guard = flightSearchGuard({
            job,
            airports: {outbound: selectedOutboundAirport, inbound: selectedInboundAirport},
        });

        if (guard.action === 'skip') return;

        if (guard.action === 'block') {
            // Supersede any search still in flight so its results can't land over the block message.
            ++searchSeqRef.current;
            setFlightsLoading(false);
            setFlightOptions([]);
            setFlightMessage(guard.message);
            return;
        }

        const jobId = job!.id;
        const seq = ++searchSeqRef.current;
        const isStale = () => seq !== searchSeqRef.current || jobIdRef.current !== jobId;
        setFlightsLoading(true);

        try {
            const departureDate = resolveDepartureDate({
                lastDepartureTime: lastDepartureTimeRef.current,
                booked: job!.booked,
                jobTimeZone: job!.pickUpTimeZone?.text,
                pageTimeZone: timeZone,
            });

            const result = await nationwideApi.getScheduledFlightOptions({
                jobId,
                departureDate: formatDateForApiWithTzs(departureDate),
                airlineId: selectedAirline?.id,
                departureAirportId: selectedOutboundAirport?.id,
                arrivalAirportId: selectedInboundAirport?.id,
                minimumLayoverMinutes: MINIMUM_LAYOVER_MINUTES,
                includeNearbyAirports,
            });

            if (isStale()) return;

            setFlightOptions(result.flights ?? []);
            setFlightMessage(flightResultMessage(result));
            lastDepartureTimeRef.current = result.lastDepartureTime;
        } catch (error) {
            if (isStale()) return;
            console.error('Error loading flights:', error);
            setFlightMessage(flightSearchErrorMessage(error));
            setFlightOptions([]);
        } finally {
            if (seq === searchSeqRef.current) setFlightsLoading(false);
        }
    }, [job, selectedAirline, selectedOutboundAirport, selectedInboundAirport, includeNearbyAirports, timeZone]);

    const loadAgents = useCallback(async () => {
        if (!job) return;

        const jobId = job.id;
        setAgentsLoading(true);
        setAgentOptions([]);

        try {
            const agents = await nationwideApi.getAgentsForJob(jobId);
            if (jobIdRef.current !== jobId) return;

            setAgentOptions(agents);
            setAgentMessage(agents.length === 0
                ? "Sorry, we couldn't find any agents that applied to this specific job. "
                  + 'Check the job details and try again.'
                : undefined);
        } catch (error) {
            if (jobIdRef.current !== jobId) return;
            console.error('Error loading agents:', error);
            setAgentMessage("Couldn't load agents for this job. Check your connection and try again.");
        } finally {
            if (jobIdRef.current === jobId) setAgentsLoading(false);
        }
    }, [job]);

    /*
     * Re-seed for a newly targeted job (V1 `handleJobSelectionRelatedData`):
     * reset the search, load the nearby airports for both ends and default the
     * selectors from the job, or load agents for an agent job.
     */
    const loadAgentsForTarget = useEffectEvent(() => loadAgents());
    const airportDefaults = useEffectEvent(() => ({from: job?.fromAirportId, to: job?.toAirportId}));
    const jobId = job?.id;
    const assignedAgent = job?.assignedAgent;
    const assignedFlight = job?.assignedFlight;
    useEffect(() => {
        let cancelled = false;

        setFlightOptions([]);
        setFlightMessage(undefined);
        setFlightSearchText('');
        lastDepartureTimeRef.current = undefined;
        setSelectedOutboundAirport(undefined);
        setSelectedInboundAirport(undefined);
        setOutboundAirportOptions([]);
        setInboundAirportOptions([]);
        // The previous job's agent load no longer owns the spinner (its finally skips once the job moves on).
        setAgentsLoading(false);

        if (jobId === undefined) return;

        if (isAgentJob) {
            if (!assignedAgent) {
                void loadAgentsForTarget();
            } else {
                setAgentOptions([]);
                setAgentMessage('Agent already assigned to this job');
            }
            return () => { cancelled = true; };
        }

        if (assignedFlight) {
            setFlightMessage('Flight already assigned to this job');
            return () => { cancelled = true; };
        }

        void (async () => {
            const [outbound, inbound] = await Promise.all([
                nationwideApi.getNearbyAirports(jobId, true).catch(() => []),
                nationwideApi.getNearbyAirports(jobId, false).catch(() => []),
            ]);
            if (cancelled) return;

            setOutboundAirportOptions(outbound);
            setInboundAirportOptions(inbound);
            setSelectedOutboundAirport(outbound.find(a => a.id === airportDefaults().from));
            setSelectedInboundAirport(inbound.find(a => a.id === airportDefaults().to));
        })();

        return () => { cancelled = true; };
    }, [jobId, isAgentJob, assignedFlight, assignedAgent]);

    /*
     * Once both airports resolve, search. Kept separate from the seeding effect
     * so a manual airport change re-runs the search without re-fetching the
     * airport lists.
     */
    const searchOnceAirportsResolve = useEffectEvent(() => {
        if (!job || isAgentJob || job.assignedFlight) return;
        if (!selectedOutboundAirport || !selectedInboundAirport) return;
        void runFlightSearch();
    });
    useEffect(() => {
        searchOnceAirportsResolve();
    }, [job?.id, selectedOutboundAirport?.id, selectedInboundAirport?.id, selectedAirline?.id, includeNearbyAirports]);

    const filteredFlightOptions = useMemo(
        () => filterFlights(flightOptions, flightSearchText),
        [flightOptions, flightSearchText],
    );

    const uiState = useMemo(() => deriveWidgetUiState(job, {
        flightsLoading,
        flightOptions,
        agentsLoading,
        agentOptions,
    }), [job, flightsLoading, flightOptions, agentsLoading, agentOptions]);

    /** "Next day": advance the cursor a day, snap to midnight, search again. */
    const loadNextDayFlights = useCallback(() => {
        if (!job) {
            onWarning('Select a job to view flight options');
            return;
        }
        lastDepartureTimeRef.current = nextDayDeparture(lastDepartureTimeRef.current, job.booked);
        void runFlightSearch();
    }, [job, onWarning, runFlightSearch]);

    /** Changing the airline or an airport restarts paging from the beginning. */
    const resetPagingAnd = useCallback((apply: () => void) => {
        lastDepartureTimeRef.current = undefined;
        apply();
    }, []);

    return {
        // Flight state
        flightOptions,
        filteredFlightOptions,
        flightMessage,
        flightsLoading,
        flightSearchText,

        // Agent state
        agentOptions,
        agentMessage,
        agentsLoading,

        // Filters and selectors
        activeAirlineOptions,
        selectedAirline,
        includeNearbyAirports,
        outboundAirportOptions,
        inboundAirportOptions,
        selectedOutboundAirport,
        selectedInboundAirport,

        // Derived empty/loading states
        uiState,

        // Actions
        onFlightSearchChange: setFlightSearchText,
        onFilterFlightsByAirline: (airline: AirlineSuggestion | null) =>
            resetPagingAnd(() => setSelectedAirline(airline ?? undefined)),
        onToggleNearbyAirports: (value: boolean) =>
            resetPagingAnd(() => setIncludeNearbyAirports(value)),
        onOutboundAirportChange: (airport: AirportSuggestion | null) =>
            resetPagingAnd(() => setSelectedOutboundAirport(airport ?? undefined)),
        onInboundAirportChange: (airport: AirportSuggestion | null) =>
            resetPagingAnd(() => setSelectedInboundAirport(airport ?? undefined)),
        loadMoreFlights: runFlightSearch,
        loadNextDayFlights,
        reloadAgents: loadAgents,
    };
}
