import React, {useCallback, useEffect, useState} from 'react';
import {Alert, Box, Button, NumberInput, Paper, Stack, Text, Textarea} from '@mantine/core';
import {Info, Lock, Route} from 'lucide-react';

import {
    EditMilesDialogProps,
    MILES_MAX,
    MILES_REASON_MAX_LENGTH,
    MILES_REASON_MIN_LENGTH,
} from './types';
import {Icon} from '../../common/icon/Icon';
import {DialogFooter, DialogHeader, DialogShell, dialogContentBg, sectionLabelProps, sectionPaperProps} from '../shared/mantine';
import {errorMessageOf} from '../../../utils/errorMessage';

export const EditMilesDialog: React.FC<EditMilesDialogProps> = ({
    open,
    jobNumber,
    miles,
    isManual,
    readOnly = false,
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

    const trimmedReason = reason.trim();
    const reasonValid = trimmedReason.length >= MILES_REASON_MIN_LENGTH;
    const milesValid = typeof value === 'number' && value >= 0 && value <= MILES_MAX;
    const unchanged = isManual && value === miles;

    const submit = useCallback(async (newMiles: number | null) => {
        try {
            setIsSaving(true);
            await onSubmit(newMiles, trimmedReason);
        } catch (error: unknown) {
            console.error('Error saving miles:', error);
            showToast(`Couldn't save miles. ${errorMessageOf(error, 'Try again.')}`, 'error');
        } finally {
            setIsSaving(false);
        }
    }, [onSubmit, trimmedReason, showToast]);

    const handleSave = useCallback(() => {
        if (typeof value === 'number') void submit(value);
    }, [submit, value]);

    const disabled = isSaving || readOnly;

    return (
        <DialogShell opened={open} onClose={onClose} label="Edit miles" trapFocus={false}>
            <DialogHeader
                icon={<Icon lucide={readOnly ? Lock : Route}/>}
                title="Miles"
                subtitle={readOnly ? `View only — job ${jobNumber} is locked` : `Job ${jobNumber}`}
                onClose={onClose}
                closeDisabled={isSaving}
            />
            <Box p="lg" bg={dialogContentBg}>
                <Stack gap="lg">
                    <Paper {...sectionPaperProps}>
                        <Text {...sectionLabelProps}>Priced on</Text>
                        <Text fw={600}>{miles.toFixed(1)} miles ({isManual ? 'entered manually' : 'calculated from the route'})</Text>
                    </Paper>

                    <NumberInput
                        label="Miles"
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

                    <Textarea
                        label="Reason"
                        description={`${MILES_REASON_MIN_LENGTH}–${MILES_REASON_MAX_LENGTH} characters. Kept on the job's history.`}
                        value={reason}
                        onChange={event => setReason(event.currentTarget.value)}
                        maxLength={MILES_REASON_MAX_LENGTH}
                        autosize
                        minRows={2}
                        maxRows={4}
                        required
                        disabled={disabled}
                    />

                    <Alert variant="light" color="blue" icon={<Icon lucide={Info}/>}>
                        Rate is recalculated from these miles. A price you've set by hand is left as it is.
                        Changing an address won't replace manual miles.
                    </Alert>
                </Stack>
            </Box>
            <DialogFooter
                onCancel={onClose}
                cancelLabel={readOnly ? 'Close' : 'Cancel'}
                onConfirm={handleSave}
                confirmLabel={isSaving ? 'Saving…' : 'Save miles'}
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
