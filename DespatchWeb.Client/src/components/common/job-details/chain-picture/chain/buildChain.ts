/**
 * Builds the ChainModel from the data the two real pages already hold.
 * These two functions are the bridge back to production: keep them free of sample data.
 */
import type {IJob} from '../../JobDetails.types';
import type {
    ChainExtras, ChainLeg, ChainModel, ChainStop, LegKind, LegStatus, StopKind,
} from './chainModel';
import type {Leg, ScheduleLookups} from './scheduleTypes';
import {
    jobLegCard, jobStopCard, scheduleAreaCard, scheduleClientAddressCard, scheduleDepotCard, scheduleLinehaulCard, scheduleLocalLegCard,
} from './fieldMaps';

const NO_EXTRAS: ChainExtras = {itemsLabel: '', itemCount: 0, legs: {}, stops: {}};

/** The leg kind is not stored on a job. Production reads it from the job-number suffix; so does this. */
export function legKindOfJob(job: IJob, isOnlyJob: boolean): LegKind {
    // Not isAgentJob: the server sets that for most non-flight services. An agent is on the job only when one is assigned.
    if (job.isAgentAssigned || job.assignedAgent) return 'agent';
    if (job.isFlightJob || job.isFlightAssigned || job.assignedFlight) return 'flight';
    if (isOnlyJob) return 'direct';
    const no = (job.jobNo ?? '').toUpperCase();
    if (/LHP$/.test(no)) return 'collection';
    if (/LH\d+$/.test(no)) return 'linehaul';
    if (/DEL$/.test(no)) return 'delivery';
    return 'direct';
}

const placeName = (line1: string | undefined, fallback: string) => (line1?.trim() ? line1.trim() : fallback);

function sentence(kind: LegKind, from: string, to: string, carrier?: string): string {
    switch (kind) {
        case 'collection': return `Van collects from ${from} and takes it to ${to}`;
        case 'linehaul': return `Truck from ${from} to ${to}`;
        case 'flight': return `${carrier ? `Flight ${carrier}` : 'Flight'} from ${from} to ${to}`;
        case 'delivery': return `Van delivers from ${from} to ${to}`;
        case 'agent': return `${carrier ?? 'Partner carrier'} carries it from ${from} to ${to}`;
        default: return `One driver takes it from ${from} to ${to}`;
    }
}

function jobStatus(job: IJob, anyEarlierOpen: boolean): LegStatus {
    if (job.resolvedIsComplete || job.done) return 'done';
    return anyEarlierOpen ? 'upcoming' : 'active';
}

/**
 * Job Details: `jobs` is useJobDetail().sortedRelatedJobs (parent first, then legs in travel order).
 * A family of one is a single-part job. In a family, the parent is the whole shipment and each
 * child is one leg.
 */
export function chainFromJobs(jobs: IJob[], extras: ChainExtras = NO_EXTRAS): ChainModel {
    const parent = jobs[0];
    if (!parent) return {subject: 'job', title: '', itemsLabel: '', itemCount: 0, stops: [], legs: []};
    const legJobs = jobs.length > 1 ? jobs.slice(1) : jobs;
    const single = jobs.length === 1;
    const kinds = legJobs.map(j => legKindOfJob(j, single));

    const stops: ChainStop[] = [];
    const legs: ChainLeg[] = [];
    let anyOpen = false;

    legJobs.forEach((job, i) => {
        const x = extras.legs[String(job.id)];
        const kind = kinds[i] ?? 'direct';
        if (i === 0) {
            stops.push({
                id: 's0', kind: 'pickup',
                name: placeName(job.pickupAddress?.addressLine1, job.from),
                place: job.fromSuburbName, time: job._readyStr,
                badges: extras.stops.s0?.badges ?? [], tote: extras.stops.s0?.tote,
                ...jobStopCard(job, 'from', 'pickup'),
            });
        }
        const last = i === legJobs.length - 1;
        const stopId = `s${i + 1}`;
        const beside: LegKind[] = [kind, kinds[i + 1]].filter(Boolean) as LegKind[];
        const stopKind: StopKind = last ? 'delivery' : beside.includes('flight') ? 'airport' : 'depot';
        stops.push({
            id: stopId, kind: stopKind,
            name: placeName(job.deliveryAddress?.addressLine1, job.to),
            place: job.toSuburbName || job.toCity, time: job._deliverByTimeStr,
            badges: extras.stops[stopId]?.badges ?? [], tote: extras.stops[stopId]?.tote,
            ...jobStopCard(job, 'to', stopKind),
        });
        const carrier = x?.carrier ?? job.assignedFlight?.flightNumber ?? job.assignedAgent?.agentName ?? (job.courier || undefined);
        const status = x?.status ?? jobStatus(job, anyOpen);
        if (status !== 'done') anyOpen = true;
        legs.push({
            id: `leg-${job.id}`, kind, status,
            label: sentence(kind, stops[i]?.name ?? '', stops[i + 1]?.name ?? '', carrier),
            fromStopId: stops[i]?.id ?? '', toStopId: stopId,
            jobId: job.id, jobNo: job.jobNo, carrier, serviceName: job.speedName,
            depart: job._puTimeStr, arrive: job._completedTimeStr,
            badges: x?.badges ?? [], tote: x?.tote,
            ...jobLegCard(job, kind),
            tab: job.jobNo !== parent.jobNo && job.jobNo.startsWith(parent.jobNo) ? job.jobNo.slice(parent.jobNo.length) : job.jobNo,
        });
    });

    return {
        subject: 'job', title: parent.jobNo,
        itemsLabel: extras.itemsLabel || `${parent.items ?? 1} item${(parent.items ?? 1) === 1 ? '' : 's'}`,
        itemCount: extras.itemCount || parent.items || 1,
        stops, legs,
    };
}

/**
 * Schedule editor: `legs` is ChainBuilder's own state. Depot legs become stops; collection,
 * linehaul and delivery legs become movements. Leg ids are the index in the editor's array, so a
 * click on the picture can open the matching leg card.
 */
export function chainFromSchedule(legs: Leg[], look: ScheduleLookups, extras: ChainExtras = NO_EXTRAS): ChainModel {
    const stops: ChainStop[] = [];
    const out: ChainLeg[] = [];
    const stopByDepot = new Map<number, string>();

    const addStop = (kind: StopKind, name: string, place: string, depotId?: number, card?: Partial<ChainStop>, fresh = false): string => {
        // The picture is drawn in leg order, so a depot is the same stop only when the freight is standing there now.
        if (!fresh && depotId !== undefined && stops.length && stopByDepot.get(depotId) === here) return here;
        const id = `s${stops.length}`;
        stops.push({id, kind, name, place, badges: extras.stops[id]?.badges ?? [], tote: extras.stops[id]?.tote, ...card});
        if (depotId !== undefined) stopByDepot.set(depotId, id);
        return id;
    };
    /** A depot is drawn as an airport only when a flight run touches it. Nothing on the depot says so. */
    const flightDepots = new Set<number>();
    legs.forEach(l => {
        if (l.type !== 'linehaul' || l.linehaulRunId === null || look.runs[l.linehaulRunId]?.mode !== 'flight') return;
        if (l.fromDepotId !== null) flightDepots.add(l.fromDepotId);
        if (l.toDepotId !== null) flightDepots.add(l.toDepotId);
    });
    const depotStop = (depotId: number | null, fresh = false): string => {
        const d = depotId !== null ? look.depots[depotId] : undefined;
        const air = depotId !== null && flightDepots.has(depotId);
        return addStop(air ? 'airport' : 'depot', d?.name ?? 'Depot not chosen', d?.place ?? '', depotId ?? undefined, scheduleDepotCard(d?.name, air), fresh);
    };
    const decorateLast = (extra: Partial<ChainLeg>) => {
        const last = out[out.length - 1];
        if (last) Object.assign(last, extra);
    };
    const nameOf = (stopId: string) => stops.find(s => s.id === stopId)!.name;
    let here = '';

    const firstCollection = legs.find(l => l.type === 'collection');
    const firstDepot = legs.find(l => l.type === 'depot');
    const originCard: Partial<ChainStop> = firstCollection && firstCollection.type === 'collection'
        ? {...scheduleAreaCard(firstCollection, look), many: true}
        : scheduleClientAddressCard(firstDepot?.type === 'depot' && firstDepot.directOrigin);
    here = addStop('pickup', look.clientName, look.clientPlace, undefined, originCard);
    let pendingCollection: {index: number; leg: Leg} | null = null;

    legs.forEach((leg, index) => {
        const x = extras.legs[String(index)];
        const push = (kind: LegKind, from: string, to: string, carrier?: string, serviceName?: string, depart?: string) => {
            out.push({
                id: `leg-${index}`, kind, status: 'upcoming',
                label: sentence(kind, nameOf(from), nameOf(to), carrier),
                fromStopId: from, toStopId: to, carrier: x?.carrier ?? carrier, serviceName, depart,
                badges: x?.badges ?? [], tote: x?.tote,
            });
        };
        if (leg.type === 'collection') {
            pendingCollection = {index, leg};
        } else if (leg.type === 'depot') {
            if (leg.clientAddress || leg.directOrigin) return;
            const to = depotStop(leg.depotId);
            if (pendingCollection && to !== here) {
                const c = pendingCollection;
                const cx = extras.legs[String(c.index)];
                out.push({
                    id: `leg-${c.index}`, kind: 'collection', status: 'upcoming',
                    label: sentence('collection', nameOf(here), nameOf(to)),
                    fromStopId: here, toStopId: to, carrier: cx?.carrier,
                    serviceName: c.leg.type === 'collection' && c.leg.speedId !== null ? look.speeds[c.leg.speedId] : undefined,
                    badges: cx?.badges ?? [], tote: cx?.tote,
                    ...(c.leg.type === 'collection' ? scheduleLocalLegCard(c.leg, look) : {}), vehicle: 'van',
                });
                pendingCollection = null;
            }
            here = to;
        } else if (leg.type === 'linehaul') {
            const run = leg.linehaulRunId !== null ? look.runs[leg.linehaulRunId] : undefined;
            const from = leg.fromClientAddress ? here : depotStop(leg.fromDepotId);
            const to = depotStop(leg.toDepotId, true);
            const kind: LegKind = run?.mode === 'flight' ? 'flight' : run?.mode === 'agent' ? 'agent' : 'linehaul';
            push(kind, from, to, run?.carrier, leg.name ?? run?.name, run?.departs);
            decorateLast({...scheduleLinehaulCard(leg, look), vehicle: 'truck'});
            here = to;
        } else {
            const to = addStop('delivery', look.deliveryAreas[leg.postcodeGroupId ?? -1] ?? 'Receivers', '', undefined, {...scheduleAreaCard(leg, look), many: true});
            push('delivery', here, to, undefined, leg.speedId !== null ? look.speeds[leg.speedId] : undefined);
            decorateLast({...scheduleLocalLegCard(leg, look), vehicle: 'van'});
            here = to;
        }
    });

    return {
        subject: 'schedule', title: look.scheduleName, runsOn: look.runsOn,
        itemsLabel: extras.itemsLabel, itemCount: extras.itemCount,
        stops, legs: out,
    };
}
