import React, {useState} from 'react';
import {Button, Group, Stack, Text, TextInput} from '@mantine/core';
import {useQueryClient} from '@tanstack/react-query';
import {queryKeys} from '../../api';
import {quotesApi} from '../../api/quotesApi';
import {errorMessageOf} from '../../utils/errorMessage';
import type {QuoteRow} from '../../types/quotes';
import {showPageToast} from '../pageToasts';
import {splitAddresses} from './quoteFormat';

export const SendQuotePanel: React.FC<{quote: QuoteRow}> = ({quote}) => {
    const queryClient = useQueryClient();
    const [to, setTo] = useState(quote.sentTo?.replace(/;\s*/g, ', ') ?? '');
    const [busy, setBusy] = useState(false);
    const addresses = splitAddresses(to);

    const send = async () => {
        setBusy(true);
        try {
            await quotesApi.email(quote.jobId, addresses);
            showPageToast(`Quote ${quote.jobNumber} sent to ${addresses.join(', ')}`, 'success');
            await queryClient.invalidateQueries({queryKey: queryKeys.quotes.all});
        } catch (error) {
            showPageToast(errorMessageOf(error, "Couldn't send the quote. Try again."), 'error');
        } finally {
            setBusy(false);
        }
    };

    return (
        <Stack gap="xs" mt="md">
            <Text fw={600} size="sm">{quote.sentUtc ? 'Send again' : 'Send the quote'}</Text>
            <Group gap="xs" wrap="nowrap">
                <TextInput aria-label="Email the quote to" placeholder="Email addresses, separated by commas" value={to}
                           onChange={e => setTo(e.currentTarget.value)} style={{flex: 1}}/>
                <Button disabled={busy || addresses.length === 0} onClick={() => void send()}>{quote.sentUtc ? 'Send again' : 'Send'}</Button>
            </Group>
            <Text size="xs" c="dimmed">The customer gets an Accept link. Sending again replaces the link in the earlier email. Sending needs the booking "Create quotes" permission.</Text>
        </Stack>
    );
};
