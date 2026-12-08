import React from 'react';
import {Textarea} from '@mantine/core';
import type {PricingReasonMode} from '../../../../api/tenantSettingsApi';

export const REASON_MIN_LENGTH = 3;
export const REASON_MAX_LENGTH = 200;

export const REASON_TOO_SHORT_MESSAGE = `Type a short reason, at least ${REASON_MIN_LENGTH} characters. For example: Customer agreed rate.`;

export const isReasonValid = (reason: string, mode: PricingReasonMode): boolean =>
    mode === 'optional' || reason.trim().length >= REASON_MIN_LENGTH;

export interface ReasonFieldProps {
    value: string;
    onChange: (value: string) => void;
    mode: PricingReasonMode;
    disabled?: boolean;
    label?: string;
    autoFocus?: boolean;
}

export const ReasonField: React.FC<ReasonFieldProps> = ({value, onChange, mode, disabled, label, autoFocus}) => {
    const optional = mode === 'optional';
    const tooShort = !optional && value.trim().length > 0 && !isReasonValid(value, mode);

    return (
        <Textarea
            label={label ?? (optional ? 'Reason (optional)' : 'Reason')}
            description="Why the price changed. Kept on the job's history, not shown to the customer."
            error={tooShort ? REASON_TOO_SHORT_MESSAGE : undefined}
            value={value}
            onChange={event => onChange(event.currentTarget.value)}
            maxLength={REASON_MAX_LENGTH}
            autosize
            minRows={2}
            maxRows={4}
            required={!optional}
            disabled={disabled}
            data-autofocus={autoFocus ? true : undefined}
        />
    );
};
