import React, {useRef, useState} from 'react';
import {
    Alert, Badge, Box, Button, Group, Loader, NumberInput, Paper, Stack, Table, Text, TextInput,
} from '@mantine/core';
import {AlertCircle, Check, MessageSquareReply, TrendingDown} from 'lucide-react';
import dayjs from 'dayjs';
import utc from 'dayjs/plugin/utc';

import {DialogFooter, DialogHeader, DialogShell, dialogSize, sectionLabelProps, sectionPaperProps} from '../shared/mantine';
import {Icon} from '../../common/icon/Icon';
import {useAgentQuoteLegs, useChooseAgentQuote, useEnterAgentQuoteReply, useUnchooseAgentQuote} from '../../../hooks/useAgentQuoteRequests';
import {formatCurrency} from '../../../utils/currencyUtils';
import type {ShowToastFn} from '../../../services/toastTypes';
import type {AgentQuoteLeg, AgentQuoteReply} from '../../../types/agentQuoteRequests';
import {LEG_LABELS, STATUS_LABELS, canChoose, canEnterReply} from './agentQuoteLabels';

dayjs.extend(utc);

export interface AgentQuoteRepliesDialogProps {
    open: boolean;
    jobId: number;
    jobNo: string;
    onClose: () => void;
    showToast: ShowToastFn;
}

const UNAVAILABLE_STATUS = 503;

const errorStatus = (error: unknown): number | undefined => (error as {status?: number} | null)?.status;
const errorText = (error: unknown): string => (error as {message?: string} | null)?.message ?? 'Something went wrong.';

const repliedAt = (utcValue?: string | null) => (utcValue ? dayjs.utc(utcValue).local().format('D MMM, HH:mm') : '-');

interface ReplyFormProps {
    reply: AgentQuoteReply;
    saving: boolean;
    onSave: (price: number, note: string) => void;
    onCancel: () => void;
}

const ReplyForm: React.FC<ReplyFormProps> = ({reply, saving, onSave, onCancel}) => {
    const [price, setPrice] = useState<number | string>(reply.price ?? '');
    const [note, setNote] = useState(reply.note ?? '');
    const priceValue = typeof price === 'number' ? price : NaN;

    return (
        <Paper {...sectionPaperProps} component="form" aria-label={`Reply from ${reply.agentName}`}
               onSubmit={(event: React.FormEvent) => {
                   event.preventDefault();
                   if (priceValue >= 0) onSave(priceValue, note.trim());
               }}>
            <Text {...sectionLabelProps}>Enter their reply: {reply.agentName}</Text>
            <Group align="flex-end" wrap="wrap">
                <NumberInput label="Price" required min={0} decimalScale={2} w={140} value={price}
                             onChange={setPrice} leftSection="$"/>
                <TextInput label="Note" flex={1} miw={200} value={note}
                           onChange={event => setNote(event.currentTarget.value)}/>
                <Button type="submit" loading={saving} disabled={!(priceValue >= 0)}>Save reply</Button>
                <Button variant="default" onClick={onCancel}>Cancel</Button>
            </Group>
        </Paper>
    );
};

interface LegTableProps {
    leg: AgentQuoteLeg;
    busyQuoteId: number | null;
    onChoose: (reply: AgentQuoteReply) => void;
    onChangeChoice: (reply: AgentQuoteReply) => void;
    onEnterReply: (reply: AgentQuoteReply) => void;
}

const LegTable: React.FC<LegTableProps> = ({leg, busyQuoteId, onChoose, onChangeChoice, onEnterReply}) => (
    <Box>
        <Text {...sectionLabelProps}>
            {LEG_LABELS[leg.legType]}: {[leg.town, leg.state, leg.postCode].filter(Boolean).join(' ')}
        </Text>
        <Table stickyHeader stickyHeaderOffset={0} verticalSpacing={6} fz="sm">
            <Table.Thead>
                <Table.Tr>
                    <Table.Th>Agent</Table.Th>
                    <Table.Th>State</Table.Th>
                    <Table.Th ta="right">Price</Table.Th>
                    <Table.Th>Note</Table.Th>
                    <Table.Th>Replied</Table.Th>
                    <Table.Th>Entered by</Table.Th>
                    <Table.Th>Actions</Table.Th>
                </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
                {leg.replies.map(reply => (
                    <Table.Tr key={reply.quoteId}>
                        <Table.Td>{reply.agentName}</Table.Td>
                        <Table.Td>
                            <Badge variant={reply.isChosen ? 'filled' : 'light'} color={reply.isChosen ? 'green' : 'gray'}
                                   leftSection={reply.isChosen ? <Icon lucide={Check} size={12}/> : undefined}>
                                {STATUS_LABELS[reply.status]}
                            </Badge>
                        </Table.Td>
                        <Table.Td ta="right">
                            {reply.price == null ? '-' : (
                                <Stack gap={0} align="flex-end">
                                    <Text fw={600} fz="sm">{formatCurrency(reply.price)}</Text>
                                    {reply.isCheapest && (
                                        <Group gap={2} wrap="nowrap">
                                            <Icon lucide={TrendingDown} size={12}/>
                                            <Text fz="xs" fw={600}>Lowest</Text>
                                        </Group>
                                    )}
                                </Stack>
                            )}
                        </Table.Td>
                        <Table.Td>{reply.note || '-'}</Table.Td>
                        <Table.Td>{repliedAt(reply.repliedUtc)}</Table.Td>
                        <Table.Td>{reply.enteredBy ? `Entered by ${reply.enteredBy}` : '-'}</Table.Td>
                        <Table.Td>
                            <Group gap="xs" wrap="nowrap">
                                {canChoose(reply.status, reply.price) && (
                                    <Button size="compact-sm" variant="light" aria-label={`Choose ${reply.agentName}`} loading={busyQuoteId === reply.quoteId}
                                            onClick={() => onChoose(reply)}>
                                        Choose
                                    </Button>
                                )}
                                {reply.isChosen && (
                                    <Button size="compact-sm" variant="default" aria-label={`Change choice from ${reply.agentName}`}
                                            loading={busyQuoteId === reply.quoteId} onClick={() => onChangeChoice(reply)}>
                                        Change choice
                                    </Button>
                                )}
                                {canEnterReply(reply.status) && (
                                    <Button size="compact-sm" variant="default" aria-label={`Enter their reply for ${reply.agentName}`}
                                            leftSection={<Icon lucide={MessageSquareReply} size={14}/>}
                                            onClick={() => onEnterReply(reply)}>
                                        Enter their reply
                                    </Button>
                                )}
                            </Group>
                        </Table.Td>
                    </Table.Tr>
                ))}
            </Table.Tbody>
        </Table>
    </Box>
);

export const AgentQuoteRepliesDialog: React.FC<AgentQuoteRepliesDialogProps> = ({
    open, jobId, jobNo, onClose, showToast,
}) => {
    const {data: legs, isLoading, error, refetch} = useAgentQuoteLegs(jobId, {enabled: open, poll: open});
    const choose = useChooseAgentQuote(jobId);
    const unchoose = useUnchooseAgentQuote(jobId);
    const enterReply = useEnterAgentQuoteReply(jobId);
    const [busyQuoteId, setBusyQuoteId] = useState<number | null>(null);
    const [replyFor, setReplyFor] = useState<AgentQuoteReply | null>(null);
    const legsRef = useRef(legs);
    legsRef.current = legs;

    const handleChangeChoice = async (reply: AgentQuoteReply, announce = true) => {
        setBusyQuoteId(reply.quoteId);
        try {
            await unchoose.mutateAsync(reply.quoteId);
            if (announce) showToast(`Cleared the choice of ${reply.agentName}. Pick another reply when you are ready.`, 'success');
        } catch (err) {
            showToast(`Couldn't change the choice. ${errorText(err)}`, 'error');
        } finally {
            setBusyQuoteId(null);
        }
    };

    const handleChoose = async (reply: AgentQuoteReply) => {
        setBusyQuoteId(reply.quoteId);
        try {
            await choose.mutateAsync(reply.quoteId);
            showToast(`Chose ${reply.agentName} at ${formatCurrency(reply.price ?? 0)}. Not assigned yet.`, 'success', {
                label: 'Undo',
                persistent: true,
                onClick: () => {
                    const stillChosen = legsRef.current?.some(l => l.replies.some(r => r.quoteId === reply.quoteId && r.isChosen));
                    if (stillChosen) void handleChangeChoice(reply, false);
                    else showToast('That choice has already changed.', 'info');
                },
            });
        } catch (err) {
            showToast(`Couldn't choose ${reply.agentName}. ${errorText(err)}`, 'error');
        } finally {
            setBusyQuoteId(null);
        }
    };

    const handleSaveReply = async (reply: AgentQuoteReply, price: number, note: string) => {
        try {
            await enterReply.mutateAsync({quoteId: reply.quoteId, price, note});
            showToast(`Saved ${reply.agentName}'s reply.`, 'success');
            setReplyFor(null);
        } catch (err) {
            showToast(`Couldn't save the reply. ${errorText(err)}`, 'error');
        }
    };

    const renderBody = () => {
        if (isLoading) {
            return <Group justify="center" p="xl"><Loader aria-label="Loading agent quotes"/></Group>;
        }
        if (error) {
            const unavailable = errorStatus(error) === UNAVAILABLE_STATUS;
            return (
                <Alert color="red" icon={<Icon lucide={AlertCircle}/>}
                       title={unavailable ? 'Agent quotes are unavailable right now' : "Couldn't load agent quotes"}>
                    <Stack gap="xs" align="flex-start">
                        <Text size="sm">
                            {unavailable ? 'The quote service is not answering. Try again in a moment.' : errorText(error)}
                        </Text>
                        <Button size="compact-sm" variant="default" onClick={() => void refetch()}>Try again</Button>
                    </Stack>
                </Alert>
            );
        }
        if (!legs?.length) {
            return <Text c="dimmed" ta="center" p="xl">No agent quotes have been requested for this job yet.</Text>;
        }
        return (
            <Stack gap="lg">
                <Text size="sm" role="note">
                    Choosing a quote only sets the agreed price. It does not assign the agent or send the alert;
                    do that from Assign job. Use Change choice to clear a choice; late replies still appear here.
                </Text>
                {legs.map(leg => (
                    <LegTable key={leg.postingId} leg={leg} busyQuoteId={busyQuoteId}
                              onChoose={r => void handleChoose(r)} onChangeChoice={r => void handleChangeChoice(r)} onEnterReply={setReplyFor}/>
                ))}
                {replyFor && (
                    <ReplyForm key={replyFor.quoteId} reply={replyFor} saving={enterReply.isPending}
                               onSave={(price, note) => void handleSaveReply(replyFor, price, note)}
                               onCancel={() => setReplyFor(null)}/>
                )}
            </Stack>
        );
    };

    return (
        <DialogShell opened={open} onClose={onClose} size={dialogSize.lg} label="Agent quotes">
            <DialogHeader icon={<Icon lucide={MessageSquareReply}/>} title="Agent quotes" subtitle={`Job ${jobNo}`} onClose={onClose}/>
            <Box p="md" aria-live="polite">{renderBody()}</Box>
            <DialogFooter onCancel={onClose} cancelLabel="Close" hideConfirm/>
        </DialogShell>
    );
};
