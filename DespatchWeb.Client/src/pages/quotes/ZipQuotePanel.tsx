import React, {useState} from 'react';
import {Alert, Button, Group, Stack, Text} from '@mantine/core';
import {useQueryClient} from '@tanstack/react-query';
import {queryKeys} from '../../api';
import {quotesApi} from '../../api/quotesApi';
import {openJobInSearch} from '../../services/navigationService';
import {errorMessageOf} from '../../utils/errorMessage';
import type {QuoteRow} from '../../types/quotes';
import {showPageToast} from '../pageToasts';
import {addressCheckMessage} from './quoteFormat';

export const ZipQuotePanel: React.FC<{quote: QuoteRow}> = ({quote}) => {
    const queryClient = useQueryClient();
    const [busy, setBusy] = useState(false);
    const [needsReprice, setNeedsReprice] = useState(false);
    const [outcome, setOutcome] = useState<string | null>(null);

    const check = async (repriceDone: boolean) => {
        setBusy(true);
        try {
            const result = await quotesApi.addressCompleted(quote.jobId, repriceDone);
            setOutcome(addressCheckMessage(result));
            setNeedsReprice(result.outcome === 'RepriceRequired');
            if (result.outcome !== 'RepriceRequired') {
                showPageToast(`Quote ${quote.jobNumber}: address confirmed`, 'success');
                await queryClient.invalidateQueries({queryKey: queryKeys.quotes.all});
            }
        } catch (error) {
            showPageToast(errorMessageOf(error, "Couldn't check the address. Try again."), 'error');
        } finally {
            setBusy(false);
        }
    };

    return (
        <Alert color="yellow" mt="md" title="Priced to the centre of a ZIP">
            <Stack gap="xs">
                <Text size="sm">
                    This quote can't be accepted until the full pickup and delivery addresses are known. Edit them on the job. Saving a far-away address offers a new price: take it if it should change, then check here.
                </Text>
                <Group gap="xs">
                    <Button size="xs" variant="default" onClick={() => openJobInSearch(quote.jobId)}>Open the job</Button>
                    <Button size="xs" disabled={busy} onClick={() => void check(false)}>Check the address</Button>
                    {needsReprice && <Button size="xs" variant="default" disabled={busy} onClick={() => void check(true)}>Re-priced, confirm</Button>}
                </Group>
                {outcome && <Text size="sm" role="status">{outcome}</Text>}
            </Stack>
        </Alert>
    );
};
