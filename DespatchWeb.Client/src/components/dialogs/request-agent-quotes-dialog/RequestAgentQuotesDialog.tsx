import React, {useEffect, useMemo, useState} from 'react';
import {
    Alert, Box, Checkbox, Group, List, NumberInput, Paper, SegmentedControl, SimpleGrid, Stack, Text, TextInput,
    Textarea,
} from '@mantine/core';
import {useDebouncedValue} from '@mantine/hooks';
import {AlertCircle, Send, UserSearch} from 'lucide-react';

import {DialogFooter, DialogHeader, DialogShell, dialogSize, sectionLabelProps, sectionPaperProps} from '../shared/mantine';
import {Icon} from '../../common/icon/Icon';
import {useCreateAgentQuoteRequest, usePreviewAgentQuoteRequest} from '../../../hooks/useAgentQuoteRequests';
import type {ShowToastFn} from '../../../services/toastTypes';
import type {AgentQuoteRequestInput, AgentQuoteRequestResult, QuoteLegType} from '../../../types/agentQuoteRequests';
import {LEG_LABELS} from '../agent-quote-replies-dialog/agentQuoteLabels';

export interface QuoteAgentChoice {
    agentId: number;
    agentName: string;
    phone?: string;
    email?: string;
}

export interface QuoteRequestDefaults {
    town?: string;
    state?: string;
    postCode?: string;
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
    legType: QuoteLegType;
    airportId?: number | null;
    airportLabel?: string;
    agents: QuoteAgentChoice[];
    preselectedAgentIds?: number[];
    defaults?: QuoteRequestDefaults;
    onClose: () => void;
    onSent?: (result: AgentQuoteRequestResult) => void;
    showToast: ShowToastFn;
}

const PREVIEW_DEBOUNCE_MS = 400;
const NO_EMAIL = 'no email, phone only';

const errorText = (error: unknown): string => (error as {message?: string} | null)?.message ?? 'Something went wrong.';
const blankToNull = (value: string): string | null => (value.trim() ? value.trim() : null);

export const RequestAgentQuotesDialog: React.FC<RequestAgentQuotesDialogProps> = ({
    open, jobId, jobNo, legType: initialLeg, airportId, airportLabel, agents, preselectedAgentIds = [],
    defaults = {}, onClose, onSent, showToast,
}) => {
    const [legType, setLegType] = useState<QuoteLegType>(initialLeg);
    const [town, setTown] = useState(defaults.town ?? '');
    const [state, setState] = useState(defaults.state ?? '');
    const [postCode, setPostCode] = useState(defaults.postCode ?? '');
    const [pieces, setPieces] = useState<number | string>(defaults.pieces ?? '');
    const [weight, setWeight] = useState(defaults.weight ?? '');
    const [vehicleSize, setVehicleSize] = useState(defaults.vehicleSize ?? '');
    const [jobDate, setJobDate] = useState(defaults.jobDate ?? '');
    const [timeWindow, setTimeWindow] = useState(defaults.timeWindow ?? '');
    const [note, setNote] = useState(defaults.note ?? '');
    const [agentIds, setAgentIds] = useState<string[]>(preselectedAgentIds.map(String));
    const [result, setResult] = useState<AgentQuoteRequestResult | null>(null);

    const create = useCreateAgentQuoteRequest();
    const preview = usePreviewAgentQuoteRequest();

    const input: AgentQuoteRequestInput = useMemo(() => ({
        jobId,
        legType,
        airportId: airportId ?? null,
        town: town.trim(),
        state: blankToNull(state),
        postCode: postCode.trim(),
        pieces: typeof pieces === 'number' ? pieces : null,
        weight: blankToNull(weight),
        vehicleSize: blankToNull(vehicleSize),
        jobDate: blankToNull(jobDate),
        timeWindow: blankToNull(timeWindow),
        note: blankToNull(note),
        agentIds: agentIds.map(Number),
    }), [jobId, legType, airportId, town, state, postCode, pieces, weight, vehicleSize, jobDate, timeWindow, note, agentIds]);

    // The preview shows what the agents' email will say, so it follows the fields rather than the ticked agents.
    const previewInput = useMemo(() => ({...input, agentIds: []}), [input]);
    const [debouncedPreviewInput] = useDebouncedValue(previewInput, PREVIEW_DEBOUNCE_MS);
    const canPreview = open && !!debouncedPreviewInput.town && !!debouncedPreviewInput.postCode;
    const previewKey = JSON.stringify(debouncedPreviewInput);
    const {mutate: runPreview} = preview;
    useEffect(() => {
        if (canPreview) runPreview(debouncedPreviewInput);
        // eslint-disable-next-line react-hooks/exhaustive-deps -- previewKey is the value identity of debouncedPreviewInput
    }, [canPreview, previewKey, runPreview]);

    const canSend = !!input.town && !!input.postCode && agentIds.length > 0 && !create.isPending;

    const handleSend = async () => {
        try {
            const sent = await create.mutateAsync(input);
            setResult(sent);
            const count = sent.agents.length;
            showToast(`Quote request sent to ${count} agent${count === 1 ? '' : 's'}`, 'success');
            onSent?.(sent);
        } catch {
            // the error is shown inline from create.error so the form stays as typed
        }
    };

    const agentName = (id: number) => agents.find(agent => agent.agentId === id)?.agentName ?? `Agent ${id}`;

    const renderResult = (sent: AgentQuoteRequestResult) => (
        <Stack gap="sm">
            <Text fw={600}>Request sent. Result for each agent:</Text>
            <List listStyleType="none" spacing="xs" aria-label="Send results">
                {sent.agents.map(item => (
                    <List.Item key={item.agentId} aria-label={agentName(item.agentId)}>
                        <Text fw={500} span>{agentName(item.agentId)}</Text>
                        {': '}
                        {item.emailQueued ? 'Email queued' : (item.note ?? 'No email sent')}
                        {item.emailQueued && item.note ? ` (${item.note})` : ''}
                    </List.Item>
                ))}
            </List>
        </Stack>
    );

    const renderForm = () => (
        <Stack gap="md">
            <Paper {...sectionPaperProps}>
                <Text {...sectionLabelProps}>Leg</Text>
                <Group justify="space-between" wrap="wrap">
                    <SegmentedControl
                        aria-label="Leg"
                        value={legType}
                        onChange={value => setLegType(value as QuoteLegType)}
                        data={(Object.keys(LEG_LABELS) as QuoteLegType[]).map(value => ({value, label: LEG_LABELS[value]}))}
                    />
                    {airportLabel && <Text fz="sm">Airport: {airportLabel}</Text>}
                </Group>
            </Paper>

            <Paper {...sectionPaperProps}>
                <Text {...sectionLabelProps}>Agents</Text>
                <Checkbox.Group value={agentIds} onChange={setAgentIds} aria-label="Agents to ask">
                    <Stack gap="xs">
                        {agents.length === 0 && <Text fz="sm">No agents are available for this leg.</Text>}
                        {agents.map(agent => (
                            <Checkbox
                                key={agent.agentId}
                                value={String(agent.agentId)}
                                label={agent.agentName}
                                description={[agent.email ? null : NO_EMAIL, agent.phone].filter(Boolean).join(' - ') || undefined}
                            />
                        ))}
                    </Stack>
                </Checkbox.Group>
            </Paper>

            <Paper {...sectionPaperProps}>
                <Text {...sectionLabelProps}>What to ask</Text>
                <SimpleGrid cols={{base: 1, sm: 3}} spacing="sm">
                    <TextInput label="Town" required value={town} onChange={e => setTown(e.currentTarget.value)}/>
                    <TextInput label="State" value={state} onChange={e => setState(e.currentTarget.value)}/>
                    <TextInput label="ZIP" required value={postCode} onChange={e => setPostCode(e.currentTarget.value)}/>
                    <NumberInput label="Pieces" min={0} allowDecimal={false} value={pieces} onChange={setPieces}/>
                    <TextInput label="Weight" value={weight} onChange={e => setWeight(e.currentTarget.value)}/>
                    <TextInput label="Vehicle size" value={vehicleSize} onChange={e => setVehicleSize(e.currentTarget.value)}/>
                    <TextInput label="Date" type="date" value={jobDate} onChange={e => setJobDate(e.currentTarget.value)}/>
                    <TextInput label="Time window" value={timeWindow} onChange={e => setTimeWindow(e.currentTarget.value)}/>
                </SimpleGrid>
                <Textarea mt="sm" label="Note to agents" autosize minRows={2} value={note}
                          onChange={e => setNote(e.currentTarget.value)}/>
            </Paper>

            <Paper {...sectionPaperProps} component="section" aria-label="What agents will see">
                <Text {...sectionLabelProps}>What agents will see</Text>
                <Text fz="xs" mb={4}>Customer name, street address and contact details are never sent.</Text>
                {!canPreview && !preview.data && <Text fz="sm">Enter a town and ZIP to see the request.</Text>}
                {preview.isError && <Text fz="sm" role="alert">Couldn't load the preview: {errorText(preview.error)}</Text>}
                {preview.data && (
                    <Box>
                        <Text fw={600}>{preview.data.subject}</Text>
                        <Text fz="sm" style={{whiteSpace: 'pre-wrap'}}>{preview.data.details}</Text>
                    </Box>
                )}
            </Paper>

            {create.isError && (
                <Alert color="red" icon={<Icon lucide={AlertCircle}/>} title="The request was not sent">
                    {errorText(create.error)}
                </Alert>
            )}
        </Stack>
    );

    return (
        <DialogShell opened={open} onClose={onClose} size={dialogSize.lg} label="Request agent quotes">
            <DialogHeader icon={<Icon lucide={UserSearch}/>} title="Request agent quotes" subtitle={`Job ${jobNo}`} onClose={onClose}/>
            <Box p="md">{result ? renderResult(result) : renderForm()}</Box>
            {result ? (
                <DialogFooter onCancel={onClose} cancelLabel="Close" hideConfirm/>
            ) : (
                <DialogFooter
                    onCancel={onClose}
                    onConfirm={() => void handleSend()}
                    confirmLabel="Send request"
                    confirmIcon={<Icon lucide={Send} size={16}/>}
                    confirmDisabled={!canSend}
                    submitting={create.isPending}
                />
            )}
        </DialogShell>
    );
};
