import React, {useEffect, useMemo, useState} from 'react';
import {
    Alert, Box, Button, Checkbox, Group, List, NumberInput, Paper, SimpleGrid, Stack, Text, TextInput, Textarea,
} from '@mantine/core';
import {useDebouncedValue} from '@mantine/hooks';
import {useQueryClient} from '@tanstack/react-query';
import {AlertCircle, ArrowRight, Send, UserSearch} from 'lucide-react';

import {DialogFooter, DialogHeader, DialogShell, dialogSize, sectionLabelProps, sectionPaperProps} from '../shared/mantine';
import {Icon} from '../../common/icon/Icon';
import {queryKeys} from '../../../api';
import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import {useCreateAgentQuoteRequest, usePreviewAgentQuoteRequest} from '../../../hooks/useAgentQuoteRequests';
import type {ShowToastFn} from '../../../services/toastTypes';
import type {AgentQuoteLeg, AgentQuoteRequestInput, AgentQuoteRequestResult} from '../../../types/agentQuoteRequests';
import {LEG_LABELS} from '../agent-quote-replies-dialog/agentQuoteLabels';
import {AgentPicker, type QuoteAgentChoice} from './AgentPicker';

export type {QuoteAgentChoice} from './AgentPicker';

export type RequestLeg = 'Pickup' | 'Delivery';
const LEG_ORDER: RequestLeg[] = ['Pickup', 'Delivery'];

export interface LegDefaults {
    airportId?: number | null;
    /** Airport code or label for this leg, used to start the agent search. */
    airportLabel?: string;
    town?: string;
    state?: string;
    postCode?: string;
}

export interface QuoteRequestDefaults {
    pieces?: number;
    weight?: string;
    vehicleSize?: string;
    jobDate?: string;
    timeWindow?: string;
    note?: string;
}

export interface RequestAgentQuotesDialogProps {
    open: boolean;
    jobId: number;
    jobNo: string;
    initialLegs?: RequestLeg[];
    /** Town, state, ZIP and airport per leg, taken from the job. */
    legDefaults?: Partial<Record<RequestLeg, LegDefaults>>;
    agents: QuoteAgentChoice[];
    preselectedAgentIds?: number[];
    defaults?: QuoteRequestDefaults;
    onClose: () => void;
    onSent?: (result: AgentQuoteRequestResult) => void;
    showToast: ShowToastFn;
}

interface LegForm {
    town: string;
    state: string;
    postCode: string;
    agents: QuoteAgentChoice[];
}

type Step = 'legs' | RequestLeg | 'review' | 'sent';

const PREVIEW_DEBOUNCE_MS = 400;
const NO_LEG_DEFAULTS: Partial<Record<RequestLeg, LegDefaults>> = {};
export const PREFILL_HINT = 'Filled from the job; you can change it.';

const GATEWAY_TIMEOUT = 504;
const SENT_BUT_UNCONFIRMED = 'Sent, confirm in the replies view';

const errorText = (error: unknown): string => (error as {message?: string} | null)?.message ?? 'Something went wrong.';
const blankToNull = (value: string): string | null => (value.trim() ? value.trim() : null);

/** Pulls an airport code out of "STL" or "St Louis Lambert (STL)"; empty when there is none. */
export const airportCodeOf = (label?: string): string => {
    const text = label?.trim() ?? '';
    if (/^[A-Za-z]{3}$/.test(text)) return text.toUpperCase();
    return /\(([A-Za-z]{3})\)/.exec(text)?.[1]?.toUpperCase() ?? '';
};

const locationText = (form: LegForm) => [form.town, form.state, form.postCode].filter(Boolean).join(' ');

export const RequestAgentQuotesDialog: React.FC<RequestAgentQuotesDialogProps> = ({
    open, jobId, jobNo, initialLegs = ['Delivery'], legDefaults = NO_LEG_DEFAULTS, agents, preselectedAgentIds = [],
    defaults = {}, onClose, onSent, showToast,
}) => {
    const [legs, setLegs] = useState<RequestLeg[]>(() => LEG_ORDER.filter(leg => initialLegs.includes(leg)));
    const [forms, setForms] = useState<Record<RequestLeg, LegForm>>(() => {
        const preselected = agents.filter(agent => preselectedAgentIds.includes(agent.agentId));
        const form = (leg: RequestLeg): LegForm => ({
            town: legDefaults[leg]?.town ?? '',
            state: legDefaults[leg]?.state ?? '',
            postCode: legDefaults[leg]?.postCode ?? '',
            agents: preselected,
        });
        return {Pickup: form('Pickup'), Delivery: form('Delivery')};
    });
    const [pieces, setPieces] = useState<number | string>(defaults.pieces ?? '');
    const [weight, setWeight] = useState(defaults.weight ?? '');
    const [vehicleSize, setVehicleSize] = useState(defaults.vehicleSize ?? '');
    const [jobDate, setJobDate] = useState(defaults.jobDate ?? '');
    const [timeWindow, setTimeWindow] = useState(defaults.timeWindow ?? '');
    const [note, setNote] = useState(defaults.note ?? '');
    const [step, setStep] = useState<Step>('legs');
    const [fromReview, setFromReview] = useState(false);
    const [results, setResults] = useState<Partial<Record<RequestLeg, AgentQuoteRequestResult>>>({});
    const [sendError, setSendError] = useState<string | null>(null);
    const [sending, setSending] = useState(false);

    const queryClient = useQueryClient();
    const create = useCreateAgentQuoteRequest();
    const preview = usePreviewAgentQuoteRequest();

    const updateForm = (leg: RequestLeg, patch: Partial<LegForm>) =>
        setForms(current => ({...current, [leg]: {...current[leg], ...patch}}));

    const buildInput = (leg: RequestLeg, withAgents: boolean): AgentQuoteRequestInput => ({
        jobId,
        legType: leg,
        airportId: legDefaults[leg]?.airportId ?? null,
        town: forms[leg].town.trim(),
        state: blankToNull(forms[leg].state),
        postCode: forms[leg].postCode.trim(),
        pieces: typeof pieces === 'number' ? pieces : null,
        weight: blankToNull(weight),
        vehicleSize: blankToNull(vehicleSize),
        jobDate: blankToNull(jobDate),
        timeWindow: blankToNull(timeWindow),
        note: blankToNull(note),
        agentIds: withAgents ? forms[leg].agents.map(agent => agent.agentId) : [],
    });

    const currentLeg = step === 'Pickup' || step === 'Delivery' ? step : null;
    const previewInput = useMemo(
        () => (currentLeg ? buildInput(currentLeg, false) : null),
        // eslint-disable-next-line react-hooks/exhaustive-deps -- buildInput closes over the fields listed here
        [currentLeg, jobId, forms, legDefaults, pieces, weight, vehicleSize, jobDate, timeWindow, note],
    );
    const [debouncedPreviewInput] = useDebouncedValue(previewInput, PREVIEW_DEBOUNCE_MS);
    const canPreview = open && !!debouncedPreviewInput?.town && !!debouncedPreviewInput.postCode;
    const previewKey = JSON.stringify(debouncedPreviewInput);
    const {mutate: runPreview} = preview;
    const previewIsCurrent = !!currentLeg && preview.variables?.legType === currentLeg;
    const previewData = canPreview && previewIsCurrent ? preview.data : undefined;
    useEffect(() => {
        if (canPreview && debouncedPreviewInput) runPreview(debouncedPreviewInput);
        // eslint-disable-next-line react-hooks/exhaustive-deps -- previewKey is the value identity of debouncedPreviewInput
    }, [canPreview, previewKey, runPreview]);

    const legComplete = (leg: RequestLeg) =>
        !!forms[leg].town.trim() && !!forms[leg].postCode.trim() && forms[leg].agents.length > 0;

    const stepIndex = currentLeg ? legs.indexOf(currentLeg) : -1;
    const nameOf = (leg: RequestLeg, agentId: number) =>
        forms[leg].agents.find(agent => agent.agentId === agentId)?.agentName ?? `Agent ${agentId}`;

    const goTo = (next: Step, review = false) => {
        setFromReview(review);
        setStep(next);
    };

    const next = () => {
        if (step === 'legs') goTo(legs[0] ?? 'legs');
        else if (currentLeg) goTo(fromReview || stepIndex === legs.length - 1 ? 'review' : (legs[stepIndex + 1] ?? 'review'));
    };

    const back = () => {
        if (step === 'review') goTo(legs[legs.length - 1] ?? 'legs');
        else if (currentLeg) goTo(stepIndex === 0 ? 'legs' : (legs[stepIndex - 1] ?? 'legs'));
    };

    const fetchLegs = (): Promise<AgentQuoteLeg[]> => queryClient.fetchQuery({
        queryKey: queryKeys.agentQuoteRequests.legs(jobId),
        queryFn: () => agentQuoteRequestsApi.getLegs(jobId),
        staleTime: 0,
    });

    /** A 504 means the create timed out; the posting may still have been made, so look before offering a retry. */
    const recoverTimedOutLeg = async (leg: RequestLeg, knownPostingIds: Set<number>) => {
        let current: AgentQuoteLeg[];
        try {
            current = (await fetchLegs()) ?? [];
        } catch {
            throw new Error('The request timed out and we could not check whether it went through. Check the replies view before sending again.');
        }
        const posting = current.find(item => item.legType === leg && !knownPostingIds.has(item.postingId));
        if (!posting) throw new Error('The request timed out. Nothing was sent, so you can send it again.');
        await queryClient.invalidateQueries({queryKey: queryKeys.agentQuoteRequests.all});
        return {
            postingId: posting.postingId,
            agents: posting.replies.map(item => ({agentId: item.agentId, quoteId: item.quoteId, emailQueued: false, note: SENT_BUT_UNCONFIRMED})),
        } satisfies AgentQuoteRequestResult;
    };

    const handleSend = async () => {
        setSending(true);
        setSendError(null);
        const done = {...results};
        try {
            let knownPostingIds: Set<number> | null = null;
            for (const leg of legs) {
                if (done[leg]) continue;
                try {
                    knownPostingIds ??= new Set((await fetchLegs().catch(() => []) ?? []).map(item => item.postingId));
                    try {
                        done[leg] = await create.mutateAsync(buildInput(leg, true));
                    } catch (error) {
                        if ((error as {status?: number} | null)?.status !== GATEWAY_TIMEOUT) throw error;
                        done[leg] = await recoverTimedOutLeg(leg, knownPostingIds);
                    }
                    onSent?.(done[leg]);
                } catch (error) {
                    setSendError(`${LEG_LABELS[leg]}: ${errorText(error)}`);
                    return;
                } finally {
                    setResults({...done});
                }
            }
            const count = legs.reduce((total, leg) => total + (done[leg]?.agents.length ?? 0), 0);
            showToast(`Quote request sent to ${count} agent${count === 1 ? '' : 's'}`, 'success');
            setStep('sent');
        } finally {
            setSending(false);
        }
    };

    const renderLegsStep = () => (
        <Stack gap="md">
            <Paper {...sectionPaperProps}>
                <Text {...sectionLabelProps}>Legs to ask about</Text>
                <Checkbox.Group value={legs} onChange={value => setLegs(LEG_ORDER.filter(leg => value.includes(leg)))}
                                aria-label="Legs to ask about"
                                description="Tick both for door to door. Each leg is asked separately.">
                    <Group mt="xs">
                        {LEG_ORDER.map(leg => <Checkbox key={leg} value={leg} label={LEG_LABELS[leg]}/>)}
                    </Group>
                </Checkbox.Group>
            </Paper>
            <Paper {...sectionPaperProps}>
                <Text {...sectionLabelProps}>Shipment details</Text>
                <SimpleGrid cols={{base: 1, sm: 3}} spacing="sm">
                    <NumberInput label="Pieces" min={0} allowDecimal={false} value={pieces} onChange={setPieces}/>
                    <TextInput label="Weight" value={weight} onChange={e => setWeight(e.currentTarget.value)}/>
                    <TextInput label="Vehicle size" value={vehicleSize} onChange={e => setVehicleSize(e.currentTarget.value)}/>
                    <TextInput label="Date" type="date" value={jobDate} onChange={e => setJobDate(e.currentTarget.value)}/>
                    <TextInput label="Time window" value={timeWindow} onChange={e => setTimeWindow(e.currentTarget.value)}/>
                </SimpleGrid>
                <Textarea mt="sm" label="Note to agents" autosize minRows={2} value={note}
                          onChange={e => setNote(e.currentTarget.value)}/>
            </Paper>
        </Stack>
    );

    const renderLegStep = (leg: RequestLeg) => {
        const form = forms[leg];
        const airportCode = airportCodeOf(legDefaults[leg]?.airportLabel);
        return (
            <Stack gap="md">
                <Text fw={600} role="status">Leg {stepIndex + 1} of {legs.length}: {LEG_LABELS[leg]}</Text>
                <Paper {...sectionPaperProps}>
                    <Text {...sectionLabelProps}>Where to</Text>
                    <SimpleGrid cols={{base: 1, sm: 3}} spacing="sm">
                        <TextInput label="Town" required value={form.town} onChange={e => updateForm(leg, {town: e.currentTarget.value})}/>
                        <TextInput label="State" value={form.state} onChange={e => updateForm(leg, {state: e.currentTarget.value})}/>
                        <TextInput label="ZIP" required value={form.postCode} onChange={e => updateForm(leg, {postCode: e.currentTarget.value})}/>
                    </SimpleGrid>
                    <Text fz="xs" mt={4}>{PREFILL_HINT}</Text>
                </Paper>
                <Paper {...sectionPaperProps}>
                    <Text {...sectionLabelProps}>Agents</Text>
                    <AgentPicker
                        key={leg}
                        jobId={jobId}
                        leg={leg}
                        defaultQuery={airportCode || form.postCode}
                        jobAgents={agents}
                        selected={form.agents}
                        onChange={selected => updateForm(leg, {agents: selected})}
                    />
                </Paper>
                <Paper {...sectionPaperProps} component="section" aria-label="What agents will see">
                    <Text {...sectionLabelProps}>What agents will see</Text>
                    <Text fz="xs" mb={4}>Customer name, street address and contact details are never sent.</Text>
                    {!canPreview && <Text fz="sm">Enter a town and ZIP to see the request.</Text>}
                    {preview.isError && previewIsCurrent && <Text fz="sm" role="alert">Couldn't load the preview: {errorText(preview.error)}</Text>}
                    {previewData && (
                        <Box>
                            <Text fw={600}>{previewData.subject}</Text>
                            <Text fz="sm" style={{whiteSpace: 'pre-wrap'}}>{previewData.details}</Text>
                        </Box>
                    )}
                </Paper>
            </Stack>
        );
    };

    const renderReview = () => (
        <Stack gap="md">
            <Text fw={600}>Check your answers before sending</Text>
            {legs.map((leg, index) => (
                <Paper key={leg} {...sectionPaperProps} aria-label={`${LEG_LABELS[leg]} summary`}>
                    <Group justify="space-between" align="flex-start" wrap="nowrap">
                        <Stack gap={2}>
                            <Text {...sectionLabelProps}>Leg {index + 1} of {legs.length}: {LEG_LABELS[leg]}</Text>
                            <Text fz="sm">{locationText(forms[leg])}</Text>
                            <Text fz="sm">{forms[leg].agents.map(agent => agent.agentName).join(', ')}</Text>
                        </Stack>
                        <Button variant="subtle" size="compact-sm" aria-label={`Change ${LEG_LABELS[leg]}`} disabled={!!results[leg]}
                                onClick={() => goTo(leg, true)}>
                            Change
                        </Button>
                    </Group>
                </Paper>
            ))}
            {sendError && (
                <Alert color="red" icon={<Icon lucide={AlertCircle}/>} title="The request was not sent">
                    {sendError}
                    {Object.keys(results).length > 0 && ' The legs already sent will not be sent again.'}
                </Alert>
            )}
        </Stack>
    );

    const renderSent = () => (
        <Stack gap="md">
            <Text fw={600}>Request sent. Result for each agent:</Text>
            {legs.map(leg => (
                <Box key={leg}>
                    <Text {...sectionLabelProps}>{LEG_LABELS[leg]}</Text>
                    <List listStyleType="none" spacing="xs" aria-label={`${LEG_LABELS[leg]} send results`}>
                        {results[leg]?.agents.map(item => (
                            <List.Item key={item.agentId} aria-label={nameOf(leg, item.agentId)}>
                                <Text fw={500} span>{nameOf(leg, item.agentId)}</Text>
                                {': '}
                                {item.emailQueued ? 'Email queued' : (item.note ?? 'No email sent')}
                                {item.emailQueued && item.note ? ` (${item.note})` : ''}
                            </List.Item>
                        ))}
                    </List>
                </Box>
            ))}
        </Stack>
    );

    const body = step === 'sent' ? renderSent()
        : step === 'review' ? renderReview()
        : currentLeg ? renderLegStep(currentLeg)
        : renderLegsStep();

    const renderFooter = () => {
        if (step === 'sent') return <DialogFooter onCancel={onClose} cancelLabel="Close" hideConfirm/>;
        const backButton = step === 'legs' ? undefined : (
            <Button variant="default" onClick={back} disabled={sending} miw={100}>Back</Button>
        );
        if (step === 'review') {
            return (
                <DialogFooter
                    onCancel={onClose}
                    secondaryAction={backButton}
                    onConfirm={() => void handleSend()}
                    confirmLabel="Send request"
                    confirmIcon={<Icon lucide={Send} size={16}/>}
                    submitting={sending}
                />
            );
        }
        const canNext = step === 'legs' ? legs.length > 0 : !!currentLeg && legComplete(currentLeg);
        const label = fromReview ? 'Back to summary' : (currentLeg && stepIndex < legs.length - 1) || step === 'legs' ? 'Next' : 'Review';
        return (
            <DialogFooter
                onCancel={onClose}
                secondaryAction={backButton}
                onConfirm={next}
                confirmLabel={label}
                confirmIcon={<Icon lucide={ArrowRight} size={16}/>}
                confirmDisabled={!canNext}
            />
        );
    };

    return (
        <DialogShell opened={open} onClose={onClose} size={dialogSize.lg} label="Request agent quotes">
            <DialogHeader icon={<Icon lucide={UserSearch}/>} title="Request agent quotes" subtitle={`Job ${jobNo}`} onClose={onClose}/>
            <Box p="md">{body}</Box>
            {renderFooter()}
        </DialogShell>
    );
};
