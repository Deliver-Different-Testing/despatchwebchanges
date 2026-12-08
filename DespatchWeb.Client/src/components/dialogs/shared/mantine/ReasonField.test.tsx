import React from 'react';
import {fireEvent, screen} from '@testing-library/react';
import {renderWithMantine} from '../../../../test/utils';
import {ReasonField, isReasonValid} from './ReasonField';

describe('ReasonField', () => {
    it('is a required 3-200 character field by default', () => {
        renderWithMantine(<ReasonField value="" onChange={vi.fn()}/>);

        expect(screen.getByLabelText(/^Reason/)).toBeRequired();
        expect(screen.getByText(/3–200 characters/)).toBeInTheDocument();
    });

    it('is labelled optional and not required when optional', () => {
        renderWithMantine(<ReasonField value="" onChange={vi.fn()} optional/>);

        expect(screen.getByLabelText(/Reason \(optional\)/)).not.toBeRequired();
        expect(screen.getByText(/Up to 200 characters/)).toBeInTheDocument();
    });

    it('caps the text at 200 characters', () => {
        renderWithMantine(<ReasonField value="" onChange={vi.fn()} optional/>);

        expect(screen.getByLabelText(/Reason/)).toHaveAttribute('maxlength', '200');
    });

    it('reports typed text through onChange', async () => {
        const onChange = vi.fn();
        renderWithMantine(<ReasonField value="" onChange={onChange}/>);

        fireEvent.change(screen.getByLabelText(/Reason/), {target: {value: 'Agreed'}});

        expect(onChange).toHaveBeenCalledWith('Agreed');
    });

    it('treats a trimmed reason of 3 or more characters as valid when it is mandatory', () => {
        expect(isReasonValid(' ab ')).toBe(false);
        expect(isReasonValid(' abc ')).toBe(true);
    });
});
