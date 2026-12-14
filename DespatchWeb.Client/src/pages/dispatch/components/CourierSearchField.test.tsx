import React from 'react';
import { setupUser } from '../../../test/utils/setupUser';
import {render, screen, waitFor} from '@testing-library/react';

const useCourierSearchMock = vi.fn();
vi.mock('../../../hooks/useCourierApi', () => ({
    useCourierSearch: (...args: unknown[]) => useCourierSearchMock(...args),
}));

const getExactCourierByCodeMock = vi.fn();
vi.mock('../../../api/courierApi', () => ({
    getExactCourierByCode: (...args: unknown[]) => getExactCourierByCodeMock(...args),
}));

import {CourierSearchField} from './CourierSearchField';
import {MantineTestProvider} from '../../../test/utils';

function renderField(overrides: Partial<React.ComponentProps<typeof CourierSearchField>> = {}) {
    const onSelect = vi.fn();
    const showToast = vi.fn();
    render(
        <MantineTestProvider>
            <CourierSearchField onSelect={onSelect} showToast={showToast} {...overrides} />
        </MantineTestProvider>,
    );
    return {onSelect, showToast};
}

describe('CourierSearchField', () => {
    beforeEach(() => {
        useCourierSearchMock.mockReset();
        getExactCourierByCodeMock.mockReset();
        useCourierSearchMock.mockReturnValue({
            data: [{id: 9, text: '101 - Alice'}, {id: 10, text: '102 - Bob'}],
            isFetching: false,
        });
        getExactCourierByCodeMock.mockResolvedValue(null);
    });

    it('renders a courier search input and searches from a single character', () => {
        renderField();
        expect(screen.getByLabelText('Search courier')).toBeInTheDocument();
        // Courier codes can be one digit, so this field lowers the shared 2-char floor.
        expect(useCourierSearchMock).toHaveBeenCalledWith('', {minLength: 1});
    });

    it('calls onSelect with the chosen courier', async () => {
        const user = setupUser();
        const {onSelect} = renderField();

        // Open the dropdown (options come from the mocked search hook).
        await user.click(screen.getByLabelText('Search courier'));
        await user.click(await screen.findByRole('option', {name: '101 - Alice'}));

        expect(onSelect).toHaveBeenCalledWith({id: 9, text: '101 - Alice'});
    });

    it('picks the exact code match on Enter rather than the first substring hit', async () => {
        const user = setupUser();
        useCourierSearchMock.mockReturnValue({
            data: [{id: 1, text: '178 (Ann Smith)'}, {id: 2, text: '78 (Bob Jones)'}],
            isFetching: false,
        });
        const {onSelect} = renderField();

        await user.type(screen.getByLabelText('Search courier'), '78');
        // The exact-code match is the only option offered, so Enter cannot pick 178.
        expect(await screen.findByRole('option', {name: '78 (Bob Jones)'})).toBeInTheDocument();
        expect(screen.queryByRole('option', {name: '178 (Ann Smith)'})).not.toBeInTheDocument();

        await user.keyboard('{Enter}');

        expect(onSelect).toHaveBeenCalledWith({id: 2, text: '78 (Bob Jones)'});
        expect(getExactCourierByCodeMock).not.toHaveBeenCalled();
    });

    it('searches for the code without a leading # and picks the exact code on Enter', async () => {
        const user = setupUser();
        useCourierSearchMock.mockImplementation((term: string) => ({
            data: term === '3'
                ? [{id: 7, text: '3 (Cara Lee)', code: '3'}, {id: 8, text: '30 (Dan Ho)', code: '30'}]
                : [],
            isFetching: false,
        }));
        const {onSelect} = renderField();

        await user.type(screen.getByLabelText('Search courier'), '#3');
        await waitFor(() => expect(useCourierSearchMock).toHaveBeenLastCalledWith('3', {minLength: 1}));
        await screen.findByRole('option', {name: '3 (Cara Lee)'});
        await user.keyboard('{Enter}');

        expect(onSelect).toHaveBeenCalledWith({id: 7, text: '3 (Cara Lee)', code: '3'});
    });

    it('falls back to an exact-code lookup when the search returns nothing', async () => {
        const user = setupUser();
        useCourierSearchMock.mockReturnValue({data: [], isFetching: false});
        getExactCourierByCodeMock.mockResolvedValue({id: 78, text: '78: Bob Jones'});
        const {onSelect} = renderField();

        const input = screen.getByLabelText('Search courier');
        await user.type(input, '78');
        await user.keyboard('{Enter}');

        await waitFor(() => expect(onSelect).toHaveBeenCalledWith({id: 78, text: '78: Bob Jones'}));
        expect(getExactCourierByCodeMock).toHaveBeenCalledWith('78');
        // V1 cleared the code box so the next code can be typed straight away.
        // Re-query: clearing remounts the picker, so the original node is stale.
        await waitFor(() => expect(screen.getByLabelText('Search courier')).toHaveValue(''));
    });

    it('warns and selects nothing when no courier has the typed code', async () => {
        const user = setupUser();
        useCourierSearchMock.mockReturnValue({data: [], isFetching: false});
        getExactCourierByCodeMock.mockResolvedValue(null);
        const {onSelect, showToast} = renderField();

        await user.type(screen.getByLabelText('Search courier'), '999');
        await user.keyboard('{Enter}');

        await waitFor(() =>
            expect(showToast).toHaveBeenCalledWith('No courier found with code 999', 'warning'));
        expect(onSelect).not.toHaveBeenCalled();
    });

    it('reports a failed lookup separately from a code that does not exist', async () => {
        const user = setupUser();
        useCourierSearchMock.mockReturnValue({data: [], isFetching: false});
        getExactCourierByCodeMock.mockRejectedValue(new Error('boom'));
        const {onSelect, showToast} = renderField();

        await user.type(screen.getByLabelText('Search courier'), '78');
        await user.keyboard('{Enter}');

        await waitFor(() =>
            expect(showToast).toHaveBeenCalledWith("Couldn't look up courier code 78. Check your connection and try again.", 'error'));
        expect(onSelect).not.toHaveBeenCalled();
    });
});
