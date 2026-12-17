import React from 'react';
import {screen} from '@testing-library/react';
import {renderWithMantine} from '../../test/utils';
import {setupUser} from '../../test/utils/setupUser';
import {JobListLegendDialog} from './JobListLegendDialog';

describe('JobListLegendDialog', () => {
    it('explains that one marker shows per row and groups markers by precedence', () => {
        renderWithMantine(<JobListLegendDialog open onClose={vi.fn()}/>);

        expect(screen.getByText('Column legend')).toBeInTheDocument();
        expect(screen.getByText(/single marker here — the highest-priority one/i)).toBeInTheDocument();

        // Sections ordered to mirror the column precedence
        expect(screen.getByText('Job type')).toBeInTheDocument();
        expect(screen.getByText('Needs attention')).toBeInTheDocument();
        expect(screen.getByText('Status')).toBeInTheDocument();
        expect(screen.getByText('Context')).toBeInTheDocument();

        // Status dots
        expect(screen.getByText('Urgent')).toBeInTheDocument();
        expect(screen.getByText('In transit')).toBeInTheDocument();
        expect(screen.getByText('Done')).toBeInTheDocument();
        expect(screen.getByText('Active')).toBeInTheDocument();

        // Job-type / attention / context markers
        expect(screen.getByText('Flight')).toBeInTheDocument();
        expect(screen.getByText('Chilled')).toBeInTheDocument();
        expect(screen.getByText('Partner job')).toBeInTheDocument();
        expect(screen.getByText('Late delivery')).toBeInTheDocument();
        expect(screen.getByText('Related job')).toBeInTheDocument();
    });

    it('consolidates the flight legs into one row instead of four', () => {
        renderWithMantine(<JobListLegendDialog open onClose={vi.fn()}/>);

        // The single "Flight" row lists the legs...
        expect(screen.getByText('Pickup leg')).toBeInTheDocument();
        expect(screen.getByText('Delivery leg')).toBeInTheDocument();
        // ...rather than four separate "Flight …" labels.
        expect(screen.queryByText('Flight pickup')).not.toBeInTheDocument();
        expect(screen.queryByText('Unknown Flight')).not.toBeInTheDocument();
    });

    it('calls onClose from the Close button and the header close button', async () => {
        const onClose = vi.fn();
        renderWithMantine(<JobListLegendDialog open onClose={onClose}/>);
        const user = setupUser();

        await user.click(screen.getByRole('button', {name: 'Close'}));
        await user.click(screen.getByRole('button', {name: 'Close dialog'}));

        expect(onClose).toHaveBeenCalledTimes(2);
    });

    it('renders nothing when closed', () => {
        renderWithMantine(<JobListLegendDialog open={false} onClose={vi.fn()}/>);
        expect(screen.queryByText('Column legend')).not.toBeInTheDocument();
    });
});

describe('JobListLegendDialog row colours', () => {
    it('explains the Direct and Chilled row colours and lists coloured speeds', () => {
        renderWithMantine(
            <JobListLegendDialog open onClose={vi.fn()} speeds={[{id: 4, name: 'Overnight', colour: 'teal'}]}/>,
        );

        expect(screen.getByText('Row colours')).toBeInTheDocument();
        expect(screen.getByText('Direct and chilled')).toBeInTheDocument();
        expect(screen.getByText('Speeds')).toBeInTheDocument();
        expect(screen.getByText('Overnight')).toBeInTheDocument();
    });

    it('omits the Speeds section when no speed has a colour', () => {
        renderWithMantine(<JobListLegendDialog open onClose={vi.fn()}/>);

        expect(screen.queryByText('Speeds')).not.toBeInTheDocument();
    });
});
