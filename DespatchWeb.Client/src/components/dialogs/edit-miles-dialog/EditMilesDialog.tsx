import React, {useCallback, useEffect, useState} from 'react';
import {Alert, Box, Button, NumberInput, Paper, Stack, Text} from '@mantine/core';
import {Info, Lock, Route} from 'lucide-react';

import {EditMilesDialogProps, MILES_MAX} from './types';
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

export const EditMilesDialog: React.FC<EditMilesDialogProps> = ({
    open,
    jobNumber,
    miles,
    isManual,
    readOnly = false,
    unit = 'miles',
    onClose,
    onSubmit,
    showToast,
}) => {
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
    const noun = isKm ? 'distance' : 'miles';
    const trimmedReason = reason.trim();
    const reasonValid = isReasonValid(reason);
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

    return (
        <DialogShell opened={open} onClose={onClose} label={`Edit ${noun}`} trapFocus={false}>
            <DialogHeader
                icon={<Icon lucide={readOnly ? Lock : Route}/>}
                title={unit === 'km' ? 'Distance' : 'Miles'}
                subtitle={readOnly ? `View only — job ${jobNumber} is locked` : `Job ${jobNumber}`}
                onClose={onClose}
                closeDisabled={isSaving}
            />
            <Box p="lg" bg={dialogContentBg}>
                <Stack gap="lg">
                    <Paper {...sectionPaperProps}>
                        <Text {...sectionLabelProps}>Priced on</Text>
                        <Text fw={600}>{miles.toFixed(1)} {unit} ({isManual ? 'entered manually' : 'calculated from the route'})</Text>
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

                    <ReasonField value={reason} onChange={setReason} disabled={disabled}/>

                    <Alert variant="light" color="blue" icon={<Icon lucide={Info}/>}>
                        Rate is recalculated from {isKm ? 'this distance' : 'these miles'}. A price you've set by hand is left as it is.
                        Changing an address won't replace {isKm ? 'a manual distance' : 'manual miles'}.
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
                        Revert to calculated
                    </Button>
                ) : undefined}
            />
        </DialogShell>
    );
};

export default EditMilesDialog;
