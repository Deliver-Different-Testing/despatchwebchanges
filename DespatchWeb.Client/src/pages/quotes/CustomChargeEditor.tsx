import React, {useState} from 'react';
import {ActionIcon, Button, Group, Stack, Text, TextInput} from '@mantine/core';
import {useQueryClient} from '@tanstack/react-query';
import {X} from 'lucide-react';
import {queryKeys} from '../../api';
import {quotesApi} from '../../api/quotesApi';
import {errorMessageOf} from '../../utils/errorMessage';
import {formatCurrency} from '../../utils/currencyUtils';
import type {QuoteDetail} from '../../types/quotes';
import {showPageToast} from '../pageToasts';
import {customChargeProblem, MAX_CUSTOM_CHARGE_DESCRIPTION, parseChargeAmount} from './customCharge';

export const CustomChargeEditor: React.FC<{detail: QuoteDetail}> = ({detail}) => {
    const queryClient = useQueryClient();
    const [description, setDescription] = useState('');
    const [amount, setAmount] = useState('');
    const [busy, setBusy] = useState(false);
    const jobId = detail.quote.jobId;
    const custom = detail.breakdown.filter(line => line.isCustom);
    const problem = description || amount ? customChargeProblem({description, amount}) : 'empty';

    // Say why Add is disabled, but not while the amount is simply not typed yet (the word Fuel and a too-long description are wrong whatever the amount).
    const shownProblem = problem && problem !== 'empty' && (amount.trim() !== '' || /fuel/i.test(description) || description.trim().length > MAX_CUSTOM_CHARGE_DESCRIPTION) ? problem : null;

    const refresh = () => queryClient.invalidateQueries({queryKey: queryKeys.quotes.all});

    const add = async () => {
        setBusy(true);
        try {
            await quotesApi.addCustomCharge(jobId, description.trim(), parseChargeAmount(amount));
            setDescription('');
            setAmount('');
            showPageToast('Custom charge added. The quote must be sent again at the new price.', 'success');
            await refresh();
        } catch (error) {
            showPageToast(errorMessageOf(error, "Couldn't add the custom charge. Try again."), 'error');
        } finally {
            setBusy(false);
        }
    };

    const remove = async (id: number) => {
        setBusy(true);
        try {
            await quotesApi.removeCustomCharge(jobId, id);
            showPageToast('Custom charge removed. The quote must be sent again at the new price.', 'success');
            await refresh();
        } catch (error) {
            showPageToast(errorMessageOf(error, "Couldn't remove the custom charge. Try again."), 'error');
        } finally {
            setBusy(false);
        }
    };

    return (
        <Stack gap="xs" mt="md">
            <Text fw={600} size="sm">Custom charges</Text>
            {custom.map(line => (
                <Group key={line.id} justify="space-between" wrap="nowrap">
                    <Text size="sm">{line.name}: {formatCurrency(line.amount)}</Text>
                    <ActionIcon variant="subtle" color="gray" aria-label={`Remove ${line.name}`} disabled={busy} onClick={() => void remove(line.id)}>
                        <X size={14}/>
                    </ActionIcon>
                </Group>
            ))}
            <Group gap="xs" align="flex-start" wrap="nowrap">
                <TextInput aria-label="Custom charge description" placeholder="Description (e.g. Third man)" maxLength={100} value={description}
                           onChange={e => setDescription(e.currentTarget.value)} style={{flex: 1}}/>
                <TextInput aria-label="Custom charge amount" placeholder="Amount" inputMode="decimal" value={amount}
                           onChange={e => setAmount(e.currentTarget.value)} w={110}/>
                <Button disabled={busy || problem !== null} onClick={() => void add()}>Add</Button>
            </Group>
            {shownProblem && <Text size="xs" c="red" role="alert">{shownProblem}</Text>}
            <Text size="xs" c="dimmed">Added to the price and kept if the job is re-priced. A negative amount is a discount.</Text>
        </Stack>
    );
};
