import React, {useCallback, useState} from 'react';
import {Badge, Box, Button, Group, Switch, Table, Text, TextInput} from '@mantine/core';
import {useDebouncedValue} from '@mantine/hooks';
import {useQueryClient} from '@tanstack/react-query';
import {queryKeys} from '../../api';
import {quotesApi} from '../../api/quotesApi';
import {useQuotesList} from '../../hooks/useQuotesApi';
import type {ShowToastFn} from '../../services/toastService';
import {errorMessageOf} from '../../utils/errorMessage';
import {formatCurrency} from '../../utils/currencyUtils';
import type {QuoteResult, QuoteRow} from '../../types/quotes';
import {AcceptQuoteDialog} from './AcceptQuoteDialog';
import {QuoteDrawer} from './QuoteDrawer';
import {canAccept, canUnvoid, canVoid, instantInTenantTime, STATE_COLOUR} from './quoteFormat';

export interface QuotesPageProps {
    showToast: ShowToastFn;
    initialJobId?: number;
}

export const QuotesPage: React.FC<QuotesPageProps> = ({showToast, initialJobId}) => {
    const queryClient = useQueryClient();
    const [showExpired, setShowExpired] = useState(false);
    const [search, setSearch] = useState('');
    const [debouncedSearch] = useDebouncedValue(search, 300);
    const [openJobId, setOpenJobId] = useState<number | null>(initialJobId ?? null);
    const [accepting, setAccepting] = useState<QuoteRow | null>(null);
    const [busy, setBusy] = useState(false);
    const {data: quotes = [], isLoading, isError, refetch} = useQuotesList(showExpired, debouncedSearch.trim());

    const run = useCallback(async (action: () => Promise<QuoteResult>, done: string, failed: string) => {
        setBusy(true);
        try {
            await action();
            showToast(done, 'success');
            await queryClient.invalidateQueries({queryKey: queryKeys.quotes.all});
            return true;
        } catch (error) {
            showToast(errorMessageOf(error, failed), 'error');
            return false;
        } finally {
            setBusy(false);
        }
    }, [queryClient, showToast]);

    const accept = useCallback(async (request: {orderNumber: string | null; readyNow: boolean; readyDateTime: string | null}) => {
        if (!accepting) return;
        const quote = accepting;
        const ok = await run(() => quotesApi.accept({jobId: quote.jobId, ...request}), `Quote ${quote.jobNumber} accepted`, "Couldn't accept the quote. Try again.");
        if (ok) setAccepting(null);
    }, [accepting, run]);

    const voidQuote = useCallback((jobId: number) => {
        const quote = quotes.find(q => q.jobId === jobId);
        void run(() => quotesApi.voidQuote(jobId), `Quote ${quote?.jobNumber ?? ''} voided`.trim(), "Couldn't void the quote. Try again.");
    }, [quotes, run]);

    const unvoid = useCallback((jobId: number) => {
        const quote = quotes.find(q => q.jobId === jobId);
        void run(() => quotesApi.unvoid(jobId), `Quote ${quote?.jobNumber ?? ''} reopened with a new valid period`.trim(), "Couldn't un-void the quote. Try again.");
    }, [quotes, run]);

    const acceptFromDrawer = useCallback((jobId: number) => setAccepting(quotes.find(q => q.jobId === jobId) ?? null), [quotes]);

    return (
        <Box p="md">
            <Group mb="md" gap="md">
                <TextInput
                    placeholder="Search quote, customer, address or email"
                    aria-label="Search quotes"
                    value={search}
                    onChange={e => setSearch(e.currentTarget.value)}
                    w={340}
                />
                <Switch label="Show expired and voided" checked={showExpired} onChange={e => setShowExpired(e.currentTarget.checked)}/>
                <Text size="sm" c="dimmed" role="status">{isLoading ? 'Loading…' : `${quotes.length} quote${quotes.length === 1 ? '' : 's'}`}</Text>
            </Group>
            {isError && (
                <Text c="red" role="alert">We couldn't load the quotes. <Button size="xs" variant="default" onClick={() => void refetch()}>Try again</Button></Text>
            )}
            {!isLoading && !isError && quotes.length === 0 && <Text c="dimmed">No quotes{showExpired ? '' : ' waiting for an answer'}.</Text>}
            {quotes.length > 0 && (
                <Table highlightOnHover aria-label="Quotes">
                    <Table.Thead>
                        <Table.Tr>
                            <Table.Th>Quote</Table.Th>
                            <Table.Th>Customer</Table.Th>
                            <Table.Th>From → To</Table.Th>
                            <Table.Th>Created</Table.Th>
                            <Table.Th>Valid until</Table.Th>
                            <Table.Th ta="right">Price</Table.Th>
                            <Table.Th>State</Table.Th>
                            <Table.Th/>
                        </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                        {quotes.map(q => (
                            <Table.Tr key={q.jobId} style={{cursor: 'pointer'}} onClick={() => setOpenJobId(q.jobId)}>
                                <Table.Td><b>{q.jobNumber}</b></Table.Td>
                                <Table.Td>{q.clientName}</Table.Td>
                                <Table.Td>{q.fromAddress} → {q.toAddress}</Table.Td>
                                <Table.Td>{instantInTenantTime(q.createdUtc)}</Table.Td>
                                <Table.Td>{instantInTenantTime(q.expiresUtc)}</Table.Td>
                                <Table.Td ta="right">{formatCurrency(q.quotedAmount)}</Table.Td>
                                <Table.Td>
                                    <Badge color={STATE_COLOUR[q.state]} variant="light">{q.state}</Badge>
                                    {q.sentUtc ? null : q.state === 'Open' ? <Text size="xs" c="dimmed">Not sent</Text> : null}
                                </Table.Td>
                                <Table.Td onClick={e => e.stopPropagation()}>
                                    <Group gap={4} wrap="nowrap">
                                        {canAccept(q) && <Button size="compact-xs" disabled={busy} onClick={() => setAccepting(q)}>Accept</Button>}
                                        {canVoid(q) && <Button size="compact-xs" variant="default" disabled={busy} onClick={() => voidQuote(q.jobId)}>Void</Button>}
                                        {canUnvoid(q) && <Button size="compact-xs" variant="default" disabled={busy} onClick={() => unvoid(q.jobId)}>Un-void</Button>}
                                    </Group>
                                </Table.Td>
                            </Table.Tr>
                        ))}
                    </Table.Tbody>
                </Table>
            )}
            <QuoteDrawer jobId={openJobId} onClose={() => setOpenJobId(null)} onAccept={acceptFromDrawer} onVoid={voidQuote} onUnvoid={unvoid} busy={busy}/>
            <AcceptQuoteDialog quote={accepting} busy={busy} onClose={() => setAccepting(null)} onAccept={request => void accept(request)}/>
        </Box>
    );
};
