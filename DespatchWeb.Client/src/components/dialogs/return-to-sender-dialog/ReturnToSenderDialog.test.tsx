import type {Mock} from 'vitest';
import React from 'react';
import {screen, waitFor} from '@testing-library/react';
import {ReturnToSenderDialog, type ReturnToSenderDialogProps} from './ReturnToSenderDialog';
import {renderWithMantine} from '../../../test/utils';
import {setupUser} from '../../../test/utils/setupUser';
import {bookReturn, getReturnDraft} from '../../../api/returnJobApi';
import type {ReturnJobDraft} from '../../../types/returnJob';
import type {AddressViewModel} from '../../../types';

vi.mock('../../../api/returnJobApi', () => ({getReturnDraft: vi.fn(), bookReturn: vi.fn()}));
vi.mock('../../../api/jobDetailApi', () => ({getContactList: vi.fn().mockResolvedValue([{id: 33, text: 'Pat Booker'}, {id: 44, text: 'Una Other'}])}));
vi.mock('../../../hooks/useRecurringJobsApi', () => ({useSpeedList: () => ({data: [{id: 4, text: 'Standard'}, {id: 9, text: 'Express'}]})}));
vi.mock('../../../hooks/useJobApi', () => ({useVehicleSizes: () => ({data: [{id: 2, text: 'Van'}, {id: 5, text: 'Truck'}]})}));

const address = (company: string, extra: Partial<AddressViewModel> = {}): AddressViewModel => ({
    addressLine1: company, addressLine2: '', addressLine3: '1', addressLine4: 'Test St', addressLine5: 'Melbourne',
    addressLine6: 'VIC', addressLine7: '3000', addressLine8: '', fullAddress: `${company}, 1 Test St`, ...extra,
});

const draft = (overrides: Partial<ReturnJobDraft> = {}): ReturnJobDraft => ({
    jobId: 500, jobNumber: 'E500', clientId: 7, accountName: 'Crisis Client', contactId: 33, contactName: 'Pat Booker',
    from: address('Receiver Pty'), to: address('Sender Pty'), speedId: 4, vehicleSizeId: 2,
    parcelSummary: '3 x Satchel A4, 1 x Box 10kg', refA: 'INV-1', refB: 'PO-9', depotName: null, depot: null, ineligible: null,
    ...overrides,
});

const setup = (props: Partial<ReturnToSenderDialogProps> = {}) => {
    const onClose = vi.fn();
    const onBooked = vi.fn();
    const showToast = vi.fn();
    const editAddress = vi.fn().mockResolvedValue(null);
    renderWithMantine(
        <ReturnToSenderDialog open jobId={500} jobNumber="E500" onClose={onClose} onBooked={onBooked}
                              editAddress={editAddress} showToast={showToast} {...props}/>,
        {withQueryClient: true});
    return {onClose, onBooked, showToast, editAddress};
};

describe('ReturnToSenderDialog', () => {
    beforeEach(() => {
        (getReturnDraft as Mock).mockResolvedValue(draft());
        (bookReturn as Mock).mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 25, rateFailed: false});
    });

    it('opens with the outbound filled in, delivery address as the pick-up', async () => {
        setup();

        expect(await screen.findByDisplayValue('Crisis Client')).toBeInTheDocument();
        expect(screen.getByLabelText('From')).toHaveValue('Receiver Pty, 1 Test St');
        expect(screen.getByLabelText('To')).toHaveValue('Sender Pty, 1 Test St');
        expect(screen.getByDisplayValue('3 x Satchel A4, 1 x Box 10kg')).toBeInTheDocument();
        expect(screen.getByDisplayValue('INV-1')).toBeInTheDocument();
        expect(screen.getByDisplayValue('PO-9')).toBeInTheDocument();
    });

    it('books a correct return in one click, sending no overrides', async () => {
        const user = setupUser();
        const {onBooked} = setup();
        await screen.findByDisplayValue('Crisis Client');

        await user.click(screen.getByRole('button', {name: 'Book return'}));

        await waitFor(() => expect(onBooked).toHaveBeenCalledWith({jobId: 9, jobNumber: 'E9', amount: 25, rateFailed: false}));
        expect(bookReturn).toHaveBeenCalledWith(500, {idempotencyKey: expect.any(String)});
    });

    it('sends only what the dispatcher changed', async () => {
        const user = setupUser();
        setup();
        await screen.findByDisplayValue('Crisis Client');

        await user.clear(screen.getByLabelText('Reference A'));
        await user.type(screen.getByLabelText('Reference A'), 'NEW-A');
        await user.click(screen.getByRole('button', {name: 'Book return'}));

        await waitFor(() => expect(bookReturn).toHaveBeenCalled());
        expect((bookReturn as Mock).mock.calls[0][1]).toEqual({idempotencyKey: expect.any(String), refA: 'NEW-A'});
    });

    it('uses an edited address as the override', async () => {
        const user = setupUser();
        const edited = address('Depot Pty', {latitude: -37, longitude: 144});
        const {editAddress} = setup({editAddress: vi.fn().mockResolvedValue(edited)});
        void editAddress;
        await screen.findByDisplayValue('Crisis Client');

        await user.click(screen.getByRole('button', {name: 'Change from'}));
        await waitFor(() => expect(screen.getByLabelText('From')).toHaveValue('Depot Pty, 1 Test St'));
        await user.click(screen.getByRole('button', {name: 'Book return'}));

        await waitFor(() => expect(bookReturn).toHaveBeenCalled());
        expect((bookReturn as Mock).mock.calls[0][1]).toMatchObject({from: edited});
    });

    it('offers the depot as the destination in one click', async () => {
        const user = setupUser();
        const depot = address('North Depot', {latitude: -37.5, longitude: 144.5});
        (getReturnDraft as Mock).mockResolvedValue(draft({depot, depotName: 'North depot'}));
        setup();
        await screen.findByDisplayValue('Crisis Client');

        await user.click(screen.getByRole('button', {name: /Send to depot instead/}));
        expect(screen.getByLabelText('To')).toHaveValue('North Depot, 1 Test St');
        await user.click(screen.getByRole('button', {name: 'Book return'}));

        await waitFor(() => expect(bookReturn).toHaveBeenCalled());
        expect((bookReturn as Mock).mock.calls[0][1]).toMatchObject({to: depot});
    });

    it('explains a job that cannot be returned and offers no booking', async () => {
        (getReturnDraft as Mock).mockResolvedValue(draft({ineligible: 'This job is already a return.'}));
        setup();

        expect(await screen.findByText('This job is already a return.')).toBeInTheDocument();
        expect(screen.queryByRole('button', {name: 'Book return'})).not.toBeInTheDocument();
    });

    it('keeps the form and shows the error inline when booking fails', async () => {
        const user = setupUser();
        (bookReturn as Mock).mockRejectedValue({message: 'The rate engine is down'});
        const {onBooked, showToast} = setup();
        await screen.findByDisplayValue('Crisis Client');
        await user.clear(screen.getByLabelText('Reference B'));
        await user.type(screen.getByLabelText('Reference B'), 'KEEP-ME');

        await user.click(screen.getByRole('button', {name: 'Book return'}));

        expect(await screen.findByText(/The rate engine is down/)).toBeInTheDocument();
        expect(screen.getByDisplayValue('KEEP-ME')).toBeInTheDocument();
        expect(onBooked).not.toHaveBeenCalled();
        expect(showToast).toHaveBeenCalledWith('The rate engine is down', 'error');
        expect(screen.getByRole('button', {name: 'Book return'})).toBeEnabled();
    });

    it('offers a retry when the job cannot be loaded', async () => {
        const user = setupUser();
        (getReturnDraft as Mock).mockRejectedValueOnce({message: 'Job not found.'}).mockResolvedValue(draft());
        setup();

        expect(await screen.findByText('Job not found.')).toBeInTheDocument();
        await user.click(screen.getByRole('button', {name: 'Retry'}));

        expect(await screen.findByDisplayValue('Crisis Client')).toBeInTheDocument();
    });
});
