import type {MockedFunction} from 'vitest';
import React from 'react';
import { renderWithMantine } from '../../../test/utils';
import { setupUser } from '../../../test/utils/setupUser';
import {screen, waitFor} from '@testing-library/react';
import dayjs from 'dayjs';

import {InsertToLiveDialog, type InsertToLiveDialogProps} from './InsertToLiveDialog';
import {type InsertRecurringToLiveResult, InsertToLiveScope, type PrebookListModel} from '../../../types';
import {insertScopeColors} from '../../../theme/designTokens';
import {type AddressViewModel} from '../../../types/address';

vi.mock('../../../api/recurringJobsApi', () => ({
    recurringJobsApi: {
        insertToLive: vi.fn(),
    },
}));

import {recurringJobsApi} from '../../../api/recurringJobsApi';

const mockInsertToLive = recurringJobsApi.insertToLive as MockedFunction<
    typeof recurringJobsApi.insertToLive
>;


function emptyAddress(): AddressViewModel {
    return {
        addressLine1: '', addressLine2: '', addressLine3: '', addressLine4: '',
        addressLine5: '', addressLine6: '', addressLine7: '', addressLine8: '',
        fullAddress: '',
    };
}

function createJob(overrides?: Partial<PrebookListModel>): PrebookListModel {
    return {
        id: 42,
        booked: dayjs('2026-07-06'),
        client: 'Acme Corp',
        jobNo: 'RJ-1001',
        clientId: 7,
        courier: 'Courier A',
        speed: 'Standard',
        customJobName: 'Nightly medical run',
        pickupAddress: emptyAddress(),
        deliveryAddress: emptyAddress(),
        routeId: 3,
        routeName: 'North loop',
        ...overrides,
    };
}

function createResult(overrides?: Partial<InsertRecurringToLiveResult>): InsertRecurringToLiveResult {
    return {
        bookingsMaterialised: 1,
        jobsInserted: 1,
        jobsRepriced: 0,
        insertedJobIds: [100],
        parentBookingIds: [42],
        flightsAutoAssigned: 0,
        flightsUnmatched: 0,
        ...overrides,
    };
}

function createProps(overrides?: Partial<InsertToLiveDialogProps>): InsertToLiveDialogProps {
    return {
        open: true,
        job: createJob(),
        onClose: vi.fn(),
        onSuccess: vi.fn(),
        showToast: vi.fn(),
        ...overrides,
    };
}

function renderDialog(props: InsertToLiveDialogProps) {
    return renderWithMantine(
            <InsertToLiveDialog {...props} />
    );
}

describe('InsertToLiveDialog', () => {
    beforeEach(() => {
        vi.clearAllMocks();
    });

    it('renders the title, booking identity, scope options and info guidance', () => {
        renderDialog(createProps());

        expect(screen.getByRole('dialog')).toBeInTheDocument();
        expect(screen.getByRole('heading', {name: 'Insert to live'})).toBeInTheDocument();
        // Booking identity appears in both the header subtitle and the Paper section.
        expect(screen.getAllByText(/RJ-1001/).length).toBeGreaterThan(0);
        expect(screen.getAllByText(/Nightly medical run/).length).toBeGreaterThan(0);
        expect(screen.getByText('Route: North loop')).toBeInTheDocument();
        expect(screen.getByLabelText(/Insert date/)).toBeInTheDocument();
        expect(screen.getByLabelText('Selected booking (parent + any children)')).toBeInTheDocument();
        expect(screen.getByLabelText('All Manual bookings on the same route for that date')).toBeInTheDocument();
        expect(screen.getByText(/fresh job number is minted per push/i)).toBeInTheDocument();
    });

    it('renders nothing when job is null', () => {
        renderDialog(createProps({job: null}));
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('disables the Route scope option when the booking has no route', () => {
        renderDialog(createProps({job: createJob({routeId: null, routeName: null})}));
        expect(screen.getByLabelText('All Manual bookings on the same route for that date')).toBeDisabled();
    });

    it('enables the Route scope option when the booking has a route', () => {
        renderDialog(createProps());
        expect(screen.getByLabelText('All Manual bookings on the same route for that date')).not.toBeDisabled();
    });

    it('calls onClose when Cancel is clicked', async () => {
        const user = setupUser();
        const onClose = vi.fn();
        renderDialog(createProps({onClose}));

        await user.click(screen.getByRole('button', {name: /Cancel/i}));
        expect(onClose).toHaveBeenCalled();
    });

    it('inserts with the default date and Group scope, then reports success', async () => {
        const user = setupUser();
        const onSuccess = vi.fn();
        const showToast = vi.fn();
        const result = createResult();
        mockInsertToLive.mockResolvedValue(result);

        renderDialog(createProps({onSuccess, showToast}));

        await user.click(screen.getByRole('button', {name: /Insert to live/i}));

        const expectedDate = dayjs().format('YYYY-MM-DD');
        await waitFor(() => {
            expect(mockInsertToLive).toHaveBeenCalledWith({
                jobId: 42,
                insertDate: expectedDate,
                scope: InsertToLiveScope.Group,
            });
        });
        expect(showToast).toHaveBeenCalledWith(expect.stringContaining('Inserted 1 job'), 'success');
        expect(onSuccess).toHaveBeenCalledWith(result);
    });

    it('submits the Route scope when selected', async () => {
        const user = setupUser();
        mockInsertToLive.mockResolvedValue(createResult());

        renderDialog(createProps());

        await user.click(screen.getByLabelText('All Manual bookings on the same route for that date'));
        await user.click(screen.getByRole('button', {name: /Insert to live/i}));

        await waitFor(() => {
            expect(mockInsertToLive).toHaveBeenCalledWith(
                expect.objectContaining({scope: InsertToLiveScope.Route})
            );
        });
    });

    it('warns when saved flights could not be matched', async () => {
        const user = setupUser();
        const showToast = vi.fn();
        mockInsertToLive.mockResolvedValue(createResult({flightsUnmatched: 2}));

        renderDialog(createProps({showToast}));

        await user.click(screen.getByRole('button', {name: /Insert to live/i}));

        await waitFor(() => {
            expect(showToast).toHaveBeenCalledWith(
                expect.stringContaining("couldn't be matched"),
                'warning'
            );
        });
    });

    it('surfaces the backend error message on failure', async () => {
        const user = setupUser();
        const showToast = vi.fn();
        const onSuccess = vi.fn();
        mockInsertToLive.mockRejectedValue({status: 400, statusText: 'Bad Request', message: 'Booking is not in Manual mode.'});
        const consoleError = vi.spyOn(console, 'error').mockImplementation(() => {});

        renderDialog(createProps({showToast, onSuccess}));

        await user.click(screen.getByRole('button', {name: /Insert to live/i}));

        await waitFor(() => {
            expect(showToast).toHaveBeenCalledWith('Booking is not in Manual mode.', 'error');
        });
        expect(onSuccess).not.toHaveBeenCalled();

        consoleError.mockRestore();
    });
});

describe('InsertToLiveDialog scope colours', () => {
    it('separates the two scopes by blast radius, colour plus wording', async () => {
        renderDialog(createProps());

        // Mantine puts --radio-color on the Radio root while data-* rides the input,
        // so walk up from the stamped input to whichever ancestor carries the colour.
        const colourOf = (scope: string) => {
            let node = document.querySelector(`[data-insert-scope="${scope}"]`) as HTMLElement | null;
            while (node) {
                const value = node.style.getPropertyValue('--radio-color').trim();
                if (value) return value;
                node = node.parentElement;
            }
            return undefined;
        };

        expect(colourOf('group')).toBe(insertScopeColors.group);
        expect(colourOf('route')).toBe(insertScopeColors.route);
        expect(screen.getByText(/Just this one/)).toBeInTheDocument();
        expect(screen.getByText(/Wider reach/)).toBeInTheDocument();
    });
    it('resets a Route scope when reopened for a job without a route', async () => {
        const user = setupUser();
        mockInsertToLive.mockResolvedValue(createResult());
        const props = createProps();
        const {rerender} = renderDialog(props);

        await user.click(screen.getByRole('radio', {name: /All Manual bookings/i}));
        await user.click(screen.getByRole('button', {name: /Insert to live/i}));
        await waitFor(() => expect(props.onSuccess).toHaveBeenCalled());

        rerender(<InsertToLiveDialog {...props} open={false} job={null}/>);
        rerender(<InsertToLiveDialog {...props} job={createJob({id: 43, routeId: undefined, routeName: undefined})}/>);
        await user.click(screen.getByRole('button', {name: /Insert to live/i}));

        await waitFor(() => expect(mockInsertToLive).toHaveBeenLastCalledWith(
            expect.objectContaining({jobId: 43, scope: InsertToLiveScope.Group}),
        ));
    });
});
