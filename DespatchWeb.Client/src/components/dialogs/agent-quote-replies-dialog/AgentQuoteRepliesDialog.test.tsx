import React from 'react';
import {screen, waitFor, within} from '@testing-library/react';
import {setupUser} from '../../../test/utils/setupUser';
import {renderWithMantine} from '../../../test/utils';
import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import type {AgentQuoteLeg, AgentQuoteReply} from '../../../types/agentQuoteRequests';
import {AgentQuoteRepliesDialog} from './AgentQuoteRepliesDialog';

vi.mock('../../../api/agentQuoteRequestsApi', () => ({
    agentQuoteRequestsApi: {getLegs: vi.fn(), choose: vi.fn(), unchoose: vi.fn(), enterReply: vi.fn(), preview: vi.fn(), create: vi.fn()},
}));
const api = vi.mocked(agentQuoteRequestsApi);

const reply = (over: Partial<AgentQuoteReply>): AgentQuoteReply => ({
    quoteId: 1, agentId: 1, agentName: 'Agent', phone: '', bookingEmail: '', status: 'Requested',
    note: '', isCheapest: false, isChosen: false, ...over,
});

const leg = (replies: AgentQuoteReply[]): AgentQuoteLeg => ({
    postingId: 10, jobId: 7, legType: 'Delivery', town: 'St Louis', state: 'MO', postCode: '63101', replies,
});

const replies = [
    reply({quoteId: 1, agentId: 1, agentName: 'Alpha Freight', status: 'Submitted', price: 150, note: 'Tail lift', repliedUtc: '2026-12-15T22:30:00Z', isCheapest: true}),
    reply({quoteId: 2, agentId: 2, agentName: 'Bravo Cartage', status: 'Submitted', price: 210, enteredBy: 'Sam'}),
    reply({quoteId: 3, agentId: 3, agentName: 'Charlie Logistics', status: 'DeclinedByAgent'}),
    reply({quoteId: 4, agentId: 4, agentName: 'Delta Haulage', status: 'Requested'}),
];

const chooseAlpha = replies.map(r => (r.quoteId === 1 ? {...r, status: 'Accepted' as const, isChosen: true} : r));
const chooseBravo = replies.map(r => (r.quoteId === 2 ? {...r, status: 'Accepted' as const, isChosen: true} : r));

function renderDialog(showToast = vi.fn()) {
    renderWithMantine(
        <AgentQuoteRepliesDialog open jobId={7} jobNo="12345" onClose={vi.fn()} showToast={showToast}/>,
        {withQueryClient: true},
    );
    return showToast;
}

const row = (name: string) => screen.getByRole('row', {name: new RegExp(name)});

describe('AgentQuoteRepliesDialog', () => {
    beforeEach(() => vi.clearAllMocks());

    it('announces loading', () => {
        api.getLegs.mockReturnValue(new Promise(() => undefined));
        renderDialog();
        expect(screen.getByLabelText('Loading agent quotes')).toBeInTheDocument();
    });

    it('says the service is unavailable on a 503', async () => {
        api.getLegs.mockRejectedValue({status: 503, statusText: 'x', message: 'Agent quote requests are unavailable right now.'});
        renderDialog();
        expect(await screen.findByText(/unavailable right now/i)).toBeInTheDocument();
    });

    it('shows an empty message when nothing was requested', async () => {
        api.getLegs.mockResolvedValue([]);
        renderDialog();
        expect(await screen.findByText(/No agent quotes have been requested/i)).toBeInTheDocument();
    });

    it('lists one row per agent with plain-text states, price and the lowest marked in text', async () => {
        api.getLegs.mockResolvedValue([leg(replies)]);
        renderDialog();
        await screen.findByText('Alpha Freight');
        expect(within(row('Alpha Freight')).getByText('Replied')).toBeInTheDocument();
        expect(within(row('Alpha Freight')).getByText('Lowest')).toBeInTheDocument();
        expect(within(row('Alpha Freight')).getByText('Tail lift')).toBeInTheDocument();
        expect(within(row('Bravo Cartage')).queryByText('Lowest')).not.toBeInTheDocument();
        expect(within(row('Bravo Cartage')).getByText(/Sam/)).toBeInTheDocument();
        expect(within(row('Charlie Logistics')).getByText("Can't cover")).toBeInTheDocument();
        expect(within(row('Delta Haulage')).getByText('Requested')).toBeInTheDocument();
        expect(screen.getByText(/only sets the agreed price/i)).toBeInTheDocument();
        expect(screen.getByText(/does not assign/i)).toBeInTheDocument();
    });

    it('only offers Choose on replies that carry a price', async () => {
        api.getLegs.mockResolvedValue([leg(replies)]);
        renderDialog();
        await screen.findByText('Alpha Freight');
        expect(within(row('Alpha Freight')).getByRole('button', {name: /Choose Alpha Freight/})).toBeEnabled();
        expect(within(row('Charlie Logistics')).queryByRole('button', {name: /Choose/})).not.toBeInTheDocument();
        expect(within(row('Delta Haulage')).queryByRole('button', {name: /Choose/})).not.toBeInTheDocument();
    });

    it('chooses with no confirm dialog and offers a persistent Undo that clears the choice', async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValueOnce([leg(replies)]);
        api.getLegs.mockResolvedValue([leg(chooseAlpha)]);
        api.choose.mockResolvedValue(undefined);
        api.unchoose.mockResolvedValue(undefined);
        const showToast = renderDialog();

        await user.click(await screen.findByRole('button', {name: /Choose Alpha Freight/}));

        await waitFor(() => expect(api.choose).toHaveBeenCalledWith(1, 7));
        expect(screen.queryByText(/Are you sure/i)).not.toBeInTheDocument();
        await screen.findByRole('button', {name: /Change choice from Alpha Freight/});
        const action = showToast.mock.calls[0][2];
        expect(action).toEqual(expect.objectContaining({label: 'Undo', persistent: true}));
        action.onClick();
        await waitFor(() => expect(api.unchoose).toHaveBeenCalledWith(1, 7));
    });

    it('does not undo a choice that has since moved to another quote', async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValueOnce([leg(replies)]);
        api.getLegs.mockResolvedValue([leg(chooseBravo)]);
        api.choose.mockResolvedValue(undefined);
        const showToast = renderDialog();

        await user.click(await screen.findByRole('button', {name: /Choose Alpha Freight/}));
        await waitFor(() => expect(api.choose).toHaveBeenCalledWith(1, 7));
        await screen.findByRole('button', {name: /Change choice from Bravo Cartage/});
        showToast.mock.calls[0][2].onClick();

        await waitFor(() => expect(showToast).toHaveBeenCalledWith('That choice has already changed.', 'info'));
        expect(api.unchoose).not.toHaveBeenCalled();
    });

    it('offers Change choice on the chosen row only, and it clears the choice', async () => {
        const user = setupUser();
        const chosen = [
            reply({quoteId: 1, agentId: 1, agentName: 'Alpha Freight', status: 'Accepted', price: 150, isChosen: true}),
            reply({quoteId: 2, agentId: 2, agentName: 'Bravo Cartage', status: 'Declined', price: 210}),
        ];
        api.getLegs.mockResolvedValue([leg(chosen)]);
        api.unchoose.mockResolvedValue(undefined);
        const showToast = renderDialog();
        await screen.findByText('Bravo Cartage');
        expect(within(row('Bravo Cartage')).queryByRole('button', {name: /Change choice/})).not.toBeInTheDocument();

        await user.click(within(row('Alpha Freight')).getByRole('button', {name: /Change choice/}));

        await waitFor(() => expect(api.unchoose).toHaveBeenCalledWith(1, 7));
        expect(showToast).toHaveBeenCalledWith(expect.stringContaining('Alpha Freight'), 'success');
    });

    it('says so when the choice cannot be cleared', async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValue([leg([
            reply({quoteId: 1, agentId: 1, agentName: 'Alpha Freight', status: 'Accepted', price: 150, isChosen: true}),
        ])]);
        api.unchoose.mockRejectedValue({status: 400, statusText: 'x', message: 'Nope'});
        const showToast = renderDialog();
        await user.click(await screen.findByRole('button', {name: /Change choice/}));
        await waitFor(() => expect(showToast).toHaveBeenCalledWith(expect.stringContaining("Couldn't change the choice"), 'error'));
    });

    it('keeps showing the table after a choice', async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValue([leg(replies)]);
        api.choose.mockResolvedValue(undefined);
        renderDialog();
        await user.click(await screen.findByRole('button', {name: /Choose Alpha Freight/}));
        await waitFor(() => expect(api.choose).toHaveBeenCalled());
        expect(screen.getByText('Bravo Cartage')).toBeInTheDocument();
    });

    it("sends the staff-entered reply", async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValue([leg(replies)]);
        api.enterReply.mockResolvedValue(undefined);
        const showToast = renderDialog();
        await user.click(await screen.findByRole('button', {name: /Enter their reply for Delta Haulage/}));

        await user.type(screen.getByLabelText(/Price/), '175.5');
        await user.type(screen.getByLabelText('Note'), 'By phone');
        await user.click(screen.getByRole('button', {name: 'Save reply'}));

        await waitFor(() => expect(api.enterReply).toHaveBeenCalledWith(4, {price: 175.5, note: 'By phone'}));
        expect(showToast).toHaveBeenCalledWith(expect.stringContaining('Delta Haulage'), 'success');
    });
});
