import React from 'react';
import {screen} from '@testing-library/react';
import {renderWithMantine} from '../../../../test/utils';
import {ReasonField, isReasonValid, REASON_TOO_SHORT_MESSAGE} from './ReasonField';

const HELP = "Why the price changed. Kept on the job's history, not shown to the customer.";

describe('ReasonField', () => {
    it('is marked optional and not required when the reason is optional', () => {
        renderWithMantine(<ReasonField mode="optional" value="" onChange={() => {}}/>);

        const field = screen.getByLabelText('Reason (optional)');
        expect(field).not.toBeRequired();
        expect(screen.getByText(HELP)).toBeInTheDocument();
    });

    it('is required, with the same help text and no length rule, when the reason is required', () => {
        renderWithMantine(<ReasonField mode="required" value="" onChange={() => {}}/>);

        expect(screen.getByLabelText(/^Reason/)).toBeRequired();
        expect(screen.getByText(HELP)).toBeInTheDocument();
        expect(screen.queryByText(/3.200 characters/)).not.toBeInTheDocument();
        expect(screen.queryByText(REASON_TOO_SHORT_MESSAGE)).not.toBeInTheDocument();
    });

    it('shows the length rule only once a required reason is typed but too short', () => {
        renderWithMantine(<ReasonField mode="required" value="ab" onChange={() => {}}/>);

        expect(screen.getByText(REASON_TOO_SHORT_MESSAGE)).toBeInTheDocument();
    });

    it('never shows the length rule when optional', () => {
        renderWithMantine(<ReasonField mode="optional" value="ab" onChange={() => {}}/>);

        expect(screen.queryByText(REASON_TOO_SHORT_MESSAGE)).not.toBeInTheDocument();
    });

    it('accepts any reason when optional and 3 trimmed characters when required', () => {
        expect(isReasonValid('', 'optional')).toBe(true);
        expect(isReasonValid('  a ', 'required')).toBe(false);
        expect(isReasonValid(' abc ', 'required')).toBe(true);
    });
});
