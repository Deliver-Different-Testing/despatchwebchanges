import React from 'react';
import {screen} from '@testing-library/react';
import {renderWithMantine} from '../../../../test/utils';
import {ReasonField} from './ReasonField';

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
});
