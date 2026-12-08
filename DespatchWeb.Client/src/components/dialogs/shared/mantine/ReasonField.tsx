import React from 'react';
import {Textarea} from '@mantine/core';

export const REASON_MIN_LENGTH = 3;
export const REASON_MAX_LENGTH = 200;

export const isReasonValid = (reason: string): boolean => reason.trim().length >= REASON_MIN_LENGTH;

export interface ReasonFieldProps {
    value: string;
    onChange: (value: string) => void;
    disabled?: boolean;
    label?: string;
    autoFocus?: boolean;
    optional?: boolean;
}

export const ReasonField: React.FC<ReasonFieldProps> = ({value, onChange, disabled, label = 'Reason', autoFocus, optional = false}) => (
    <Textarea
        label={optional ? `${label} (optional)` : label}
        description={optional
            ? `Up to ${REASON_MAX_LENGTH} characters. Kept on the job's history.`
            : `${REASON_MIN_LENGTH}–${REASON_MAX_LENGTH} characters. Kept on the job's history.`}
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
