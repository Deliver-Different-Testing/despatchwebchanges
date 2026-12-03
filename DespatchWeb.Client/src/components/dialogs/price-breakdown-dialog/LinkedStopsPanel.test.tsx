import React from 'react';
import {fireEvent, screen, waitFor} from '@testing-library/react';
import {LinkedStopsPanel} from './LinkedStopsPanel';
import {renderWithMantine} from '../../../test/utils';
import type {LinkedStop} from '../../../types/linkedStop';

const stops: LinkedStop[] = [
    {stopNumber: 1, jobId: 11, jobNumber: 'J-100-S1', address: '1 First St', status: 1, milesAdded: 12},
    {stopNumber: 2, jobId: 12, jobNumber: 'J-100-S2', address: null, status: 1, milesAdded: null},
];

describe('LinkedStopsPanel', () => {
    it('shows a loading state, then the stops as an ordered list with a count', async () => {
        renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve(stops)}/>);

        expect(screen.getByRole('status', {name: 'Loading linked stops'})).toBeInTheDocument();
        const list = await screen.findByRole('list', {name: '2 linked stops'});
        expect(list.tagName).toBe('OL');
        expect(screen.getByText('J-100-S1')).toBeInTheDocument();
        expect(screen.getByText('1 First St')).toBeInTheDocument();
        expect(screen.getByText('Address not recorded')).toBeInTheDocument();
    });

    it('labels the figure as the default miles added, with a dash only when it is not known', async () => {
        renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve(stops)}/>);

        expect(await screen.findByLabelText('Default miles added: 12')).toHaveTextContent('12 mi');
        expect(screen.getByLabelText('Default miles added not available')).toHaveTextContent('—');
        expect(screen.getAllByText('Default miles added')).toHaveLength(2);
    });

    it('shows a stop that adds nothing as 0 mi rather than a dash', async () => {
        const onTheWay = [{...stops[0], milesAdded: 0}];
        renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve(onTheWay)}/>);

        expect(await screen.findByLabelText('Default miles added: 0')).toHaveTextContent('0 mi');
    });

    it('shows kilometres for a non-US tenant', async () => {
        renderWithMantine(<LinkedStopsPanel jobId={100} distanceUnit="km" onGetLinkedStops={() => Promise.resolve(stops)}/>);

        expect(await screen.findByLabelText('Default miles added: 12')).toHaveTextContent('12 km');
    });

    it('says what is missing instead of rendering an empty list', async () => {
        renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve([])}/>);

        expect(await screen.findByText('No additional stops on this delivery.')).toBeInTheDocument();
        expect(screen.queryByRole('list')).not.toBeInTheDocument();
    });

    it('shows an error with a retry that loads the stops', async () => {
        const load = vi.fn()
            .mockRejectedValueOnce(new Error('boom'))
            .mockResolvedValueOnce(stops);
        renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={load}/>);

        expect(await screen.findByRole('alert')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', {name: 'Try again'}));

        await waitFor(() => expect(screen.getByRole('list', {name: '2 linked stops'})).toBeInTheDocument());
        expect(load).toHaveBeenCalledTimes(2);
    });

    describe('rating figures', () => {
        const rated: LinkedStop = {
            ...stops[0], milesAreManual: true, milesAdded: 7.25, driverPayDistance: 4,
            baseAmount: 37.5, milesAmount: 14.14, fuelAmount: 5, totalAmount: 56.64,
        };

        it('shows miles with a manual badge, and base, stop miles, fuel and total from the stored breakdown', async () => {
            renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve([rated, stops[1]])}/>);

            expect(await screen.findByLabelText('Miles: 7.25')).toHaveTextContent('7.25 mi');
            expect(screen.getByText('Manual')).toBeInTheDocument();
            expect(screen.getByText('$37.50')).toBeInTheDocument();
            expect(screen.getByText('$14.14')).toBeInTheDocument();
            expect(screen.getByText('$5.00')).toBeInTheDocument();
            expect(screen.getByText('$56.64')).toBeInTheDocument();
            expect(screen.getByLabelText('Driver pay miles: 4')).toBeInTheDocument();
            expect(screen.getAllByText('Base')).toHaveLength(1);
        });

        it('offers no edit buttons without an edit handler', async () => {
            renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={() => Promise.resolve([rated])}/>);

            await screen.findByText('J-100-S1');
            expect(screen.queryByRole('button', {name: /Edit/})).not.toBeInTheDocument();
        });

        it('opens the editor for the billed or driver pay miles of a stop and reloads after a saved change', async () => {
            const load = vi.fn().mockResolvedValue([rated]);
            const edit = vi.fn().mockResolvedValue(true);
            renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={load} onEditStopMiles={edit}/>);

            fireEvent.click(await screen.findByRole('button', {name: 'Edit miles for J-100-S1'}));
            await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
            expect(edit).toHaveBeenCalledWith(rated, 'billed');

            fireEvent.click(await screen.findByRole('button', {name: 'Edit driver pay miles for J-100-S1'}));
            await waitFor(() => expect(edit).toHaveBeenCalledWith(rated, 'driverPay'));
        });

        it('does not reload when the editor is cancelled', async () => {
            const load = vi.fn().mockResolvedValue([rated]);
            const edit = vi.fn().mockResolvedValue(false);
            renderWithMantine(<LinkedStopsPanel jobId={100} onGetLinkedStops={load} onEditStopMiles={edit}/>);

            fireEvent.click(await screen.findByRole('button', {name: 'Edit miles for J-100-S1'}));

            await waitFor(() => expect(edit).toHaveBeenCalled());
            expect(load).toHaveBeenCalledTimes(1);
        });
    });
});
