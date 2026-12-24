import React from 'react';
import {Badge, Group, Stack, Table, Text} from '@mantine/core';
import {formatCurrency} from '../../utils/currencyUtils';
import type {QuoteDetail} from '../../types/quotes';
import {instantInTenantTime, priceChanged, sentLabel, STATE_COLOUR} from './quoteFormat';
import {CustomChargeEditor} from './CustomChargeEditor';
import {SendQuotePanel} from './SendQuotePanel';
import {ZipQuotePanel} from './ZipQuotePanel';
import {canSend} from './quoteFormat';

export interface QuoteDrawerTabProps {
    detail: QuoteDetail;
}

export interface QuoteDrawerTab {
    id: string;
    label: string;
    render: React.FC<QuoteDrawerTabProps>;
}

const DetailsTab: React.FC<QuoteDrawerTabProps> = ({detail}) => {
    const {quote, items, breakdown} = detail;
    const row = (label: string, value: React.ReactNode) => value ? (
        <Group gap="xs" wrap="nowrap" align="flex-start">
            <Text size="sm" c="dimmed" w={110} style={{flexShrink: 0}}>{label}</Text>
            <Text size="sm">{value}</Text>
        </Group>
    ) : null;

    return (
        <Stack gap="xs">
            <Group gap="xs">
                <Badge color={STATE_COLOUR[quote.state]}>{quote.state}</Badge>
                {quote.pricedToZipCentre && <Badge color="yellow" variant="light">Priced to the ZIP centre</Badge>}
            </Group>
            {row('Customer', quote.clientName)}
            {row('From', quote.fromAddress)}
            {row('To', quote.toAddress)}
            {row('Service', quote.service)}
            {row('Booked by', quote.bookedBy)}
            {row('Raised from', quote.source)}
            {row('Created', instantInTenantTime(quote.createdUtc))}
            {row(quote.state === 'Open' ? 'Valid until' : 'Expiry', instantInTenantTime(quote.expiresUtc))}
            {row('Sent', sentLabel(quote))}
            {row('Items', items.map(i => `${i.quantity ?? 1} item${(i.quantity ?? 1) === 1 ? '' : 's'}${i.weight ? `, ${i.weight} kg` : ''}${i.notes ? ` (${i.notes})` : ''}`).join('; '))}
            <Text fw={600} mt="sm">Price {formatCurrency(quote.quotedAmount)}</Text>
            {priceChanged(quote) && (
                <Text size="sm" c="orange">
                    The job now costs {formatCurrency(quote.currentAmount!)}. The quote must be sent again at the new price.
                </Text>
            )}
            {breakdown.length > 0 && (
                <Table withRowBorders={false} verticalSpacing={2}>
                    <Table.Tbody>
                        {breakdown.map((c, i) => (
                            <Table.Tr key={i}>
                                <Table.Td><Text size="sm">{c.name}</Text></Table.Td>
                                <Table.Td ta="right"><Text size="sm">{formatCurrency(c.amount)}</Text></Table.Td>
                            </Table.Tr>
                        ))}
                    </Table.Tbody>
                </Table>
            )}
            {quote.pricedToZipCentre && quote.state === 'Open' && <ZipQuotePanel quote={quote}/>}
            {detail.canAddCustomCharge && <CustomChargeEditor detail={detail}/>}
            {canSend(quote) && <SendQuotePanel quote={quote}/>}
        </Stack>
    );
};

/** Tabs of the quote drawer, in order. A quote that needs agents adds its Agent quotes and Cost build tabs here. */
export const QUOTE_DRAWER_TABS: readonly QuoteDrawerTab[] = [
    {id: 'details', label: 'Details', render: DetailsTab},
];
