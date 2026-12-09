import React, {useCallback, useEffect, useState} from 'react';
import {Alert, Box, Button, NumberInput, Paper, Stack, Text} from '@mantine/core';
import {Info, Lock, Route} from 'lucide-react';

import {type EditMilesDialogProps, type EditMilesVariant, MILES_MAX} from './types';
import {Icon} from '../../common/icon/Icon';
import {
    DialogFooter,
    DialogHeader,
    DialogShell,
    ReasonField,
    dialogContentBg,
    isReasonValid,
    sectionLabelProps,
    sectionPaperProps,
} from '../shared/mantine';
import {errorMessageOf} from '../../../utils/errorMessage';
import {usePricingReasonMode} from '../../../hooks/usePricingReasonMode';

const COPY: Record<EditMilesVariant, {
    title: string;
    current: string;
    calculated: string;
    revert: string;
    note: string;
}> = {
    job: {
        title: 'Miles',
        current: 'Priced on',
        calculated: 'calculated from the route',
        revert: 'Revert to calculated',
        note: "Rate is recalculated from these miles. A price you've set by hand is left as it is. Changing an address won't replace manual miles.",
    },
    stopBilled: {
        title: 'Stop miles',
        current: 'Billed on',
        calculated: 'calculated detour',
        revert: 'Revert to calculated',
        note: "The stop's charge is recalculated from these miles. Driver pay miles are not changed.",
    },
    stopDriverPay: {
        title: 'Driver pay miles',
        current: 'Driver pay on',
        calculated: 'same as billed miles',
        revert: 'Revert to billed miles',
        note: "Driver pay for the stop is worked from these miles. The billed miles are not changed.",
    },
};

const formatMiles = (miles: number): string => miles.toFixed(Math.abs(miles * 10 - Math.round(miles * 10)) < 1e-9 ? 1 : 2);

export const EditMilesDialog: React.FC<EditMilesDialogProps> = ({
    open,
    jobNumber,
    miles,
    isManual,
    variant = 'job',
    unitLabel,
    readOnly = false,
    unit = 'miles',
    onClose,
    onSubmit,
    showToast,
}) => {
    const reasonMode = usePricingReasonMode();
    const [value, setValue] = useState<number | string>(miles);
    const [reason, setReason] = useState('');
    const [isSaving, setIsSaving] = useState(false);

    useEffect(() => {
        if (open) {
            setValue(miles);
            setReason('');
        }
    }, [open, miles]);

    const isKm = unit === 'km';
    const shownUnit = unitLabel ?? unit;
    const noun = isKm ? 'distance' : 'miles';
    const trimmedReason = reason.trim();
    const reasonValid = isReasonValid(reason, reasonMode);
    const milesValid = typeof value === 'number' && value >= 0 && value <= MILES_MAX;
    const unchanged = isManual && value === miles;

    const submit = useCallback(async (newMiles: number | null) => {
        try {
            setIsSaving(true);
            await onSubmit(newMiles, trimmedReason);
        } catch (error: unknown) {
            console.error('Error saving miles:', error);
            showToast(`Couldn't save ${noun}. ${errorMessageOf(error, 'Try again.')}`, 'error');
        } finally {
            setIsSaving(false);
        }
    }, [onSubmit, trimmedReason, showToast, noun]);

    const handleSave = useCallback(() => {
        if (typeof value === 'number') void submit(value);
    }, [submit, value]);

    const disabled = isSaving || readOnly;
    const copy = COPY[variant];

    return (
        <DialogShell opened={open} onClose={onClose} label={`Edit ${noun}`} trapFocus={false}>
            <DialogHeader
                icon={<Icon lucide={readOnly ? Lock : Route}/>}
                title={variant === 'job' && isKm ? 'Distance' : copy.title}
                subtitle={readOnly ? `View only — job ${jobNumber} is locked` : `Job ${jobNumber}`}
                onClose={onClose}
                closeDisabled={isSaving}
            />
            <Box p="lg" bg={dialogContentBg}>
                <Stack gap="lg">
                    <Paper {...sectionPaperProps}>
                        <Text {...sectionLabelProps}>{copy.current}</Text>
                        <Text fw={600}>{formatMiles(miles)} {shownUnit} ({isManual ? 'entered manually' : copy.calculated})</Text>
                    </Paper>

                    <NumberInput
                        label={unit === 'km' ? 'Kilometres' : 'Miles'}
                        value={value}
                        onChange={setValue}
                        min={0}
                        max={MILES_MAX}
                        decimalScale={2}
                        clampBehavior="strict"
                        allowNegative={false}
                        disabled={disabled}
                        data-autofocus
                    />

                    <ReasonField mode={reasonMode} value={reason} onChange={setReason} disabled={disabled}/>

                    <Alert variant="light" color="blue" icon={<Icon lucide={Info}/>}>
                        {variant === 'job' && isKm
                            ? "Rate is recalculated from this distance. A price you've set by hand is left as it is. Changing an address won't replace a manual distance."
                            : copy.note}
                    </Alert>
                </Stack>
            </Box>
            <DialogFooter
                onCancel={onClose}
                cancelLabel={readOnly ? 'Close' : 'Cancel'}
                onConfirm={handleSave}
                confirmLabel={isSaving ? 'Saving…' : `Save ${noun}`}
                confirmDisabled={!milesValid || !reasonValid || unchanged}
                hideConfirm={readOnly}
                submitting={isSaving}
                secondaryAction={!readOnly && isManual ? (
                    <Button variant="outline" onClick={() => void submit(null)} disabled={isSaving || !reasonValid}>
                        {copy.revert}
                    </Button>
                ) : undefined}
            />
        </DialogShell>
    );
};

export default EditMilesDialog;
