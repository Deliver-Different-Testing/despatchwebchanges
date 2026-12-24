import React, {useEffect, useState} from 'react';
import {Box, Radio, Stack, Text, TextInput} from '@mantine/core';
import {CircleCheckBig} from 'lucide-react';
import {Icon} from '../../components/common/icon/Icon';
import {DialogFooter, DialogHeader, DialogShell, dialogContentBg} from '../../components/dialogs/shared/mantine';
import {formatCurrency} from '../../utils/currencyUtils';
import type {QuoteRow} from '../../types/quotes';

export interface AcceptQuoteDialogProps {
    quote: QuoteRow | null;
    busy: boolean;
    onClose: () => void;
    onAccept: (request: {orderNumber: string | null; readyNow: boolean; readyDateTime: string | null}) => void;
}

export const AcceptQuoteDialog: React.FC<AcceptQuoteDialogProps> = ({quote, busy, onClose, onAccept}) => {
    const [order, setOrder] = useState('');
    const [readyNow, setReadyNow] = useState(true);
    const [date, setDate] = useState('');
    const [time, setTime] = useState('');

    useEffect(() => {
        if (!quote) return;
        setOrder('');
        setReadyNow(true);
        setDate('');
        setTime('');
    }, [quote]);

    if (!quote) return null;
    const incomplete = !readyNow && (!date || !time);

    return (
        <DialogShell opened onClose={busy ? () => undefined : onClose} label="Accept quote">
            <DialogHeader
                icon={<Icon lucide={CircleCheckBig}/>}
                title="Accept for the customer"
                subtitle={<>{quote.jobNumber} &middot; {quote.clientName}</>}
                onClose={onClose}
                closeDisabled={busy}
            />
            <Box p="lg" bg={dialogContentBg}>
                <Stack gap="sm">
                    <Text size="sm">The job goes ahead at the quoted price of {formatCurrency(quote.quotedAmount)}.</Text>
                    <TextInput label="Order number" value={order} maxLength={100} onChange={e => setOrder(e.currentTarget.value)}/>
                    <Radio.Group label="Ready" value={readyNow ? 'now' : 'at'} onChange={value => setReadyNow(value === 'now')}>
                        <Stack gap={4} mt={4}>
                            <Radio value="now" label="Ready now"/>
                            <Radio value="at" label="Ready at"/>
                        </Stack>
                    </Radio.Group>
                    {!readyNow && (
                        <Stack gap="xs">
                            <TextInput type="date" aria-label="Ready date" value={date} onChange={e => setDate(e.currentTarget.value)}/>
                            <TextInput type="time" aria-label="Ready time" value={time} onChange={e => setTime(e.currentTarget.value)}/>
                        </Stack>
                    )}
                </Stack>
            </Box>
            <DialogFooter
                onCancel={onClose}
                onConfirm={() => onAccept({orderNumber: order.trim() || null, readyNow, readyDateTime: readyNow ? null : `${date}T${time}:00`})}
                confirmLabel="Accept quote"
                confirmDisabled={incomplete}
                submitting={busy}
            />
        </DialogShell>
    );
};
