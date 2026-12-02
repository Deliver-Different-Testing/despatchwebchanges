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
});
