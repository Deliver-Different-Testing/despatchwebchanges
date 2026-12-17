import React from 'react';
import {afterEach, describe, expect, it, vi} from 'vitest';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {MantineProvider} from '@mantine/core';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {quotesApi} from '../../api/quotesApi';
import type {QuoteDetail, QuoteRow} from '../../types/quotes';
import {QuotesPage} from './QuotesPage';
import {QUOTE_DRAWER_TABS} from './quoteDrawerTabs';
import {canAccept, canUnvoid, canVoid, priceChanged} from './quoteFormat';

const quote = (over: Partial<QuoteRow> = {}): QuoteRow => ({
    jobId: 9001, jobNumber: 'UC-9001', clientId: 1, clientName: 'Acme Ltd', fromAddress: '12 Queen St', toAddress: '120 Albert St', service: 'Standard',
    bookedBy: 'Sam', quotedAmount: 240, currentAmount: 240, source: 'Booking', createdUtc: '2026-12-18T01:00:00Z', expiresUtc: '2099-01-01T00:00:00Z',
    sentUtc: null, sentTo: null, voidedUtc: null, voidReason: null, pricedToZipCentre: false, state: 'Open', ...over,
});

const detail = (q: QuoteRow, canAddCustomCharge = false): QuoteDetail => ({
    quote: q, items: [{quantity: 2, weight: 5, notes: null}], canAddCustomCharge,
    breakdown: [{id: 1, isCustom: false, name: 'Base', amount: 40}, {id: 2, isCustom: true, name: 'Third man', amount: 200}],
});

function renderPage(showToast = vi.fn(), initialJobId?: number) {
    const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
    render(
        <MantineProvider>
            <QueryClientProvider client={client}><QuotesPage showToast={showToast} initialJobId={initialJobId}/></QueryClientProvider>
        </MantineProvider>,
    );
    return showToast;
}

describe('Quotes page', () => {
    afterEach(() => { vi.restoreAllMocks(); });

    it('lists open quotes, and asks for the expired and voided ones only when switched on', async () => {
        const list = vi.spyOn(quotesApi, 'list').mockImplementation(async r => (r.showExpired
            ? [quote(), quote({jobId: 9002, jobNumber: 'UC-9002', state: 'Voided', voidReason: 'Staff', voidedUtc: '2026-12-19T01:00:00Z'})]
            : [quote()]));
        const user = userEvent.setup();
        renderPage();

        expect(await screen.findByText('UC-9001')).toBeInTheDocument();
        expect(screen.queryByText('UC-9002')).not.toBeInTheDocument();
        expect(list).toHaveBeenLastCalledWith({showExpired: false, search: undefined});

        await user.click(screen.getByLabelText('Show expired and voided'));
        expect(await screen.findByText('UC-9002')).toBeInTheDocument();
        expect(list).toHaveBeenLastCalledWith({showExpired: true, search: undefined});
    });

    it('offers Un-void on a voided quote and Accept and Void on an open one', async () => {
        vi.spyOn(quotesApi, 'list').mockResolvedValue([quote(), quote({jobId: 9002, jobNumber: 'UC-9002', state: 'Voided'})]);
        renderPage();

        const open = (await screen.findByText('UC-9001')).closest('tr')!;
        expect(within(open).getByRole('button', {name: 'Accept'})).toBeInTheDocument();
        expect(within(open).getByRole('button', {name: 'Void'})).toBeInTheDocument();
        expect(within(open).queryByRole('button', {name: 'Un-void'})).not.toBeInTheDocument();
        const voided = screen.getByText('UC-9002').closest('tr')!;
        expect(within(voided).getByRole('button', {name: 'Un-void'})).toBeInTheDocument();
        expect(within(voided).queryByRole('button', {name: 'Accept'})).not.toBeInTheDocument();
    });

    it('accepts for the customer with an order number and ready now', async () => {
        vi.spyOn(quotesApi, 'list').mockResolvedValue([quote()]);
        const accept = vi.spyOn(quotesApi, 'accept').mockResolvedValue({success: true, jobId: 9001, state: 'Accepted'});
        const user = userEvent.setup();
        const toast = renderPage();

        await user.click(within((await screen.findByText('UC-9001')).closest('tr')!).getByRole('button', {name: 'Accept'}));
        await user.type(await screen.findByLabelText('Order number'), 'PO-5150');
        await user.click(screen.getByRole('button', {name: 'Accept quote'}));

        await waitFor(() => expect(accept).toHaveBeenCalledWith({jobId: 9001, orderNumber: 'PO-5150', readyNow: true, readyDateTime: null}));
        await waitFor(() => expect(toast).toHaveBeenCalledWith('Quote UC-9001 accepted', 'success'));
    });

    it('shows the reason when the server refuses', async () => {
        vi.spyOn(quotesApi, 'list').mockResolvedValue([quote()]);
        vi.spyOn(quotesApi, 'accept').mockRejectedValue({message: 'This quote has expired.'});
        const user = userEvent.setup();
        const toast = renderPage();

        await user.click(within((await screen.findByText('UC-9001')).closest('tr')!).getByRole('button', {name: 'Accept'}));
        await user.click(await screen.findByRole('button', {name: 'Accept quote'}));

        await waitFor(() => expect(toast).toHaveBeenCalledWith('This quote has expired.', 'error'));
    });

    it('voids and un-voids from the row', async () => {
        vi.spyOn(quotesApi, 'list').mockResolvedValue([quote(), quote({jobId: 9002, jobNumber: 'UC-9002', state: 'Expired'})]);
        const voidQuote = vi.spyOn(quotesApi, 'voidQuote').mockResolvedValue({success: true, jobId: 9001, state: 'Voided'});
        const unvoid = vi.spyOn(quotesApi, 'unvoid').mockResolvedValue({success: true, jobId: 9002, state: 'Open'});
        const user = userEvent.setup();
        renderPage();

        await user.click(within((await screen.findByText('UC-9001')).closest('tr')!).getByRole('button', {name: 'Void'}));
        await waitFor(() => expect(voidQuote).toHaveBeenCalledWith(9001));
        await user.click(within(screen.getByText('UC-9002').closest('tr')!).getByRole('button', {name: 'Un-void'}));
        await waitFor(() => expect(unvoid).toHaveBeenCalledWith(9002));
    });

    it('opens the quote drawer with its details, and says when the price has moved', async () => {
        const moved = quote({currentAmount: 300});
        vi.spyOn(quotesApi, 'list').mockResolvedValue([moved]);
        vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(moved));
        const user = userEvent.setup();
        renderPage();

        await user.click(await screen.findByText('UC-9001'));
        expect(await screen.findByRole('tab', {name: 'Details'})).toBeInTheDocument();
        expect(await screen.findByText('Third man')).toBeInTheDocument();
        expect(screen.getByText(/must be sent again at the new price/)).toBeInTheDocument();
    });
});

describe('custom charges in the drawer', () => {
    afterEach(() => { vi.restoreAllMocks(); });

    const open = async (canAdd: boolean) => {
        const q = quote();
        vi.spyOn(quotesApi, 'list').mockResolvedValue([q]);
        vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(q, canAdd));
        const user = userEvent.setup();
        const toast = renderPage();
        await user.click(await screen.findByText('UC-9001'));
        await screen.findByRole('tab', {name: 'Details'});
        return {user, toast};
    };

    it('is not offered without the booking-custom-charge role action', async () => {
        await open(false);
        expect(screen.queryByText('Custom charges')).not.toBeInTheDocument();
    });

    it('adds a custom charge and says the quote must be sent again', async () => {
        const add = vi.spyOn(quotesApi, 'addCustomCharge').mockResolvedValue({success: true, jobId: 9001, state: 'Open'});
        const {user} = await open(true);

        expect(screen.getByRole('button', {name: 'Add'})).toBeDisabled();
        await user.type(screen.getByLabelText('Custom charge description'), 'Headache');
        await user.type(screen.getByLabelText('Custom charge amount'), '200');
        await user.click(screen.getByRole('button', {name: 'Add'}));

        await waitFor(() => expect(add).toHaveBeenCalledWith(9001, 'Headache', 200));
    });

    it('says why Add is disabled when the description has the word Fuel', async () => {
        const {user} = await open(true);

        await user.type(screen.getByLabelText('Custom charge description'), 'Fuel call-out');
        await user.type(screen.getByLabelText('Custom charge amount'), '10');

        expect(screen.getByRole('button', {name: 'Add'})).toBeDisabled();
        expect(screen.getByText(/can't contain the word Fuel/)).toBeInTheDocument();
    });

    it('removes a custom charge line', async () => {
        const remove = vi.spyOn(quotesApi, 'removeCustomCharge').mockResolvedValue({success: true, jobId: 9001, state: 'Open'});
        const {user} = await open(true);

        await user.click(screen.getByRole('button', {name: 'Remove Third man'}));

        await waitFor(() => expect(remove).toHaveBeenCalledWith(9001, 2));
    });
});

describe('sending a quote from the drawer', () => {
    afterEach(() => { vi.restoreAllMocks(); });

    const open = async (q: QuoteRow) => {
        vi.spyOn(quotesApi, 'list').mockResolvedValue([q]);
        vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(q));
        const user = userEvent.setup();
        renderPage();
        await user.click(await screen.findByText(q.jobNumber));
        await screen.findByRole('tab', {name: 'Details'});
        return user;
    };

    it('sends to one or more addresses', async () => {
        const email = vi.spyOn(quotesApi, 'email').mockResolvedValue({success: true, jobId: 9001, state: 'Open'});
        const user = await open(quote());

        expect(screen.getByRole('button', {name: 'Send'})).toBeDisabled();
        await user.type(screen.getByLabelText('Email the quote to'), 'ruth@acme.example, emilio@acme.example');
        await user.click(screen.getByRole('button', {name: 'Send'}));

        await waitFor(() => expect(email).toHaveBeenCalledWith(9001, ['ruth@acme.example', 'emilio@acme.example']));
    });

    it('offers Send again, with the last addresses filled in, for a quote already sent', async () => {
        await open(quote({sentUtc: '2026-12-18T02:00:00Z', sentTo: 'ruth@acme.example; emilio@acme.example'}));

        expect(screen.getByLabelText('Email the quote to')).toHaveValue('ruth@acme.example, emilio@acme.example');
        expect(screen.getByRole('button', {name: 'Send again'})).toBeEnabled();
    });

    it('cannot send an expired or voided quote', async () => {
        await open(quote({state: 'Expired'}));

        expect(screen.queryByLabelText('Email the quote to')).not.toBeInTheDocument();
    });
});

describe('a quote priced to a ZIP centre', () => {
    afterEach(() => { vi.restoreAllMocks(); });

    const open = async () => {
        const q = quote({pricedToZipCentre: true});
        vi.spyOn(quotesApi, 'list').mockResolvedValue([q]);
        vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(q));
        const user = userEvent.setup();
        renderPage();
        await user.click(await screen.findByText('UC-9001'));
        await screen.findByText('Priced to the centre of a ZIP');
        return user;
    };

    it('says the full address is needed, and the price stands when the real address is close enough', async () => {
        const check = vi.spyOn(quotesApi, 'addressCompleted').mockResolvedValue({success: true, outcome: 'PriceStands', pickupMiles: 3.2, deliveryMiles: 8, toleranceMiles: 15});
        const user = await open();

        await user.click(screen.getByRole('button', {name: 'Check the address'}));

        await waitFor(() => expect(check).toHaveBeenCalledWith(9001, false));
        expect(await screen.findByText(/within 15 miles of the ZIP centre, so the quoted price stands/)).toBeInTheDocument();
    });

    it('asks for a re-price when it is further out, then lets staff confirm once it is done', async () => {
        const check = vi.spyOn(quotesApi, 'addressCompleted')
            .mockResolvedValueOnce({success: true, outcome: 'RepriceRequired', pickupMiles: 3.2, deliveryMiles: 22.5, toleranceMiles: 15})
            .mockResolvedValueOnce({success: true, outcome: 'Repriced', pickupMiles: 3.2, deliveryMiles: 22.5, toleranceMiles: 15});
        const user = await open();

        await user.click(screen.getByRole('button', {name: 'Check the address'}));
        expect(await screen.findByText(/further than 15 miles from the ZIP centre \(delivery 22\.5 mi\)/)).toBeInTheDocument();
        await user.click(screen.getByRole('button', {name: 'Re-priced, confirm'}));

        await waitFor(() => expect(check).toHaveBeenLastCalledWith(9001, true));
    });

    it('is not shown for an ordinary quote', async () => {
        const q = quote();
        vi.spyOn(quotesApi, 'list').mockResolvedValue([q]);
        vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(q));
        const user = userEvent.setup();
        renderPage();
        await user.click(await screen.findByText('UC-9001'));
        await screen.findByRole('tab', {name: 'Details'});

        expect(screen.queryByText('Priced to the centre of a ZIP')).not.toBeInTheDocument();
    });
});

describe('a link to a quote', () => {
    afterEach(() => { vi.restoreAllMocks(); });

    it('opens that quote straight away', async () => {
        const q = quote();
        vi.spyOn(quotesApi, 'list').mockResolvedValue([q]);
        const get = vi.spyOn(quotesApi, 'get').mockResolvedValue(detail(q));
        renderPage(vi.fn(), 9001);

        expect(await screen.findByRole('tab', {name: 'Details'})).toBeInTheDocument();
        expect(get).toHaveBeenCalledWith(9001);
    });
});

describe('quote rules', () => {
    it('only an open quote can be accepted or voided; a voided or expired one can be un-voided', () => {
        expect(canAccept({state: 'Open'})).toBe(true);
        expect(canVoid({state: 'Open'})).toBe(true);
        expect(canUnvoid({state: 'Open'})).toBe(false);
        for (const state of ['Voided', 'Expired'] as const) {
            expect(canAccept({state})).toBe(false);
            expect(canUnvoid({state})).toBe(true);
        }
        expect(canUnvoid({state: 'Accepted'})).toBe(false);
    });

    it('a price that differs by a cent or more is a changed price', () => {
        expect(priceChanged({quotedAmount: 240, currentAmount: 240})).toBe(false);
        expect(priceChanged({quotedAmount: 240, currentAmount: 240.004})).toBe(false);
        expect(priceChanged({quotedAmount: 240, currentAmount: 250})).toBe(true);
        expect(priceChanged({quotedAmount: 240, currentAmount: null})).toBe(false);
    });

    it('the drawer starts with a Details tab and takes more', () => {
        expect(QUOTE_DRAWER_TABS.map(t => t.id)).toEqual(['details']);
    });
});
