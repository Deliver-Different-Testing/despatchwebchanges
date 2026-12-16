import React from 'react';
import {screen, waitFor, within} from '@testing-library/react';
import {setupUser} from '../../../test/utils/setupUser';
import {renderWithMantine} from '../../../test/utils';
import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import {RequestAgentQuotesDialog, type RequestAgentQuotesDialogProps} from './RequestAgentQuotesDialog';
import {searchStorageKey} from './AgentPicker';

vi.mock('../../../api/agentQuoteRequestsApi', () => ({
    agentQuoteRequestsApi: {
        getLegs: vi.fn(), choose: vi.fn(), unchoose: vi.fn(), enterReply: vi.fn(), preview: vi.fn(), create: vi.fn(),
        searchAgents: vi.fn(),
    },
}));
const api = vi.mocked(agentQuoteRequestsApi);

const agents = [
    {agentId: 1, agentName: 'Alpha Freight', phone: '555-0101', email: 'book@alpha.test'},
    {agentId: 2, agentName: 'Bravo Cartage', phone: '555-0202', email: ''},
];

const found = agents.map(agent => ({
    id: agent.agentId, name: agent.agentName, phone: agent.phone, bookingEmail: agent.email,
    airports: ['STL'], vehicleSizes: [], coverageAreas: [],
}));

const legDefaults = {
    Pickup: {airportId: 41, airportLabel: 'LAX', town: 'Los Angeles', state: 'CA', postCode: '90001'},
    Delivery: {airportId: 42, airportLabel: 'STL', town: 'St Louis', state: 'MO', postCode: '63101'},
};

function renderDialog(over: Partial<RequestAgentQuotesDialogProps> = {}) {
    const props: RequestAgentQuotesDialogProps = {
        open: true, jobId: 7, jobNo: '12345', initialLegs: ['Delivery'], legDefaults, agents,
        defaults: {pieces: 3}, onClose: vi.fn(), showToast: vi.fn(), ...over,
    };
    renderWithMantine(<RequestAgentQuotesDialog {...props}/>, {withQueryClient: true});
    return props;
}

const next = async (user: ReturnType<typeof setupUser>, name: RegExp | string = /^(Next|Review)$/) =>
    user.click(screen.getByRole('button', {name}));

describe('RequestAgentQuotesDialog', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        sessionStorage.clear();
        api.preview.mockResolvedValue({subject: 'Quote request: St Louis 63101', details: 'Town: St Louis\nPieces: 3'});
        api.searchAgents.mockResolvedValue(found);
    });

    it('opens on the legs to ask about with the job and shipment details', () => {
        renderDialog();
        expect(screen.getByText(/Job 12345/)).toBeInTheDocument();
        expect(screen.getByRole('checkbox', {name: 'Delivery'})).toBeChecked();
        expect(screen.getByRole('checkbox', {name: 'Pickup'})).not.toBeChecked();
        expect(screen.getByLabelText('Pieces')).toHaveValue('3');
    });

    it('cannot go on without a leg', async () => {
        const user = setupUser();
        renderDialog();
        await user.click(screen.getByRole('checkbox', {name: 'Delivery'}));
        expect(screen.getByRole('button', {name: 'Next'})).toBeDisabled();
    });

    it('prefills the leg from the job as editable fields with the hint', async () => {
        const user = setupUser();
        renderDialog();
        await next(user);
        expect(screen.getByText('Leg 1 of 1: Delivery')).toBeInTheDocument();
        expect(screen.getByLabelText(/Town/)).toHaveValue('St Louis');
        expect(screen.getByLabelText(/State/)).toHaveValue('MO');
        expect(screen.getByLabelText(/ZIP/)).toHaveValue('63101');
        expect(screen.getByText('Filled from the job; you can change it.')).toBeInTheDocument();
        await user.clear(screen.getByLabelText(/Town/));
        await user.type(screen.getByLabelText(/Town/), 'Clayton');
        expect(screen.getByLabelText(/Town/)).toHaveValue('Clayton');
    });

    it('previews exactly what the preview endpoint returns and says what is never sent', async () => {
        const user = setupUser();
        renderDialog();
        await next(user);
        const region = await screen.findByRole('region', {name: 'What agents will see'});
        expect(await within(region).findByText('Quote request: St Louis 63101')).toBeInTheDocument();
        expect(within(region).getByText(/Pieces: 3/)).toBeInTheDocument();
        expect(screen.getByText(/never sent/i)).toBeInTheDocument();
        expect(api.preview).toHaveBeenCalledWith(expect.objectContaining({jobId: 7, legType: 'Delivery', airportId: 42, town: 'St Louis'}));
    });

    it('shows the job agents in a multi-select listbox and marks agents with no email', async () => {
        const user = setupUser();
        renderDialog();
        await next(user);
        const list = await screen.findByRole('listbox', {name: /Agents/});
        await screen.findAllByRole('option');
        expect(list).toHaveAttribute('aria-multiselectable', 'true');
        expect(within(list).getAllByRole('option')).toHaveLength(2);
        expect(within(list).getByText(/no email, phone only/i)).toBeInTheDocument();
    });

    it('selects with click and keyboard, shows removable tokens and a count, and Clear and Select shown work', async () => {
        const user = setupUser();
        renderDialog();
        await next(user);
        const alpha = await screen.findByRole('option', {name: /Alpha Freight/});
        await user.click(alpha);
        expect(alpha).toHaveAttribute('aria-selected', 'true');
        expect(screen.getByText('1 selected')).toBeInTheDocument();

        screen.getByRole('option', {name: /Bravo Cartage/}).focus();
        await user.keyboard(' ');
        expect(screen.getByText('2 selected')).toBeInTheDocument();

        await user.click(screen.getByRole('button', {name: 'Remove Alpha Freight'}));
        expect(screen.getByText('1 selected')).toBeInTheDocument();

        await user.click(screen.getByRole('button', {name: 'Clear'}));
        expect(screen.queryByText(/selected/)).not.toBeInTheDocument();
        await user.click(screen.getByRole('button', {name: 'Select shown'}));
        expect(screen.getByText('2 selected')).toBeInTheDocument();
    });

    it('moves between options with the arrow keys and selects with Enter', async () => {
        const user = setupUser();
        renderDialog();
        await next(user);
        (await screen.findByRole('option', {name: /Alpha Freight/})).focus();
        await user.keyboard('{ArrowDown}');
        expect(screen.getByRole('option', {name: /Bravo Cartage/})).toHaveFocus();
        await user.keyboard('{Enter}');
        expect(screen.getByRole('option', {name: /Bravo Cartage/})).toHaveAttribute('aria-selected', 'true');
    });

    it('starts the search from the leg airport, lists results capped at ten, and shows the metro airports', async () => {
        const user = setupUser();
        const many = Array.from({length: 12}, (_, i) => ({
            id: 100 + i, name: `Agent ${i}`, phone: '555', bookingEmail: 'a@b.test',
            airports: i % 2 ? ['JFK', 'LGA'] : ['EWR'], vehicleSizes: [], coverageAreas: [],
        }));
        api.searchAgents.mockResolvedValue(many);
        renderDialog();
        await next(user);
        expect(screen.getByLabelText('Find agents')).toHaveValue('STL');
        await waitFor(() => expect(api.searchAgents).toHaveBeenCalledWith({airport: 'STL', area: ''}, expect.anything()));
        expect(await screen.findAllByRole('option')).toHaveLength(10);
        expect(screen.getByText(/12 agents found, showing the first 10/)).toBeInTheDocument();
        expect(screen.getByRole('group', {name: /Airports covered for STL/})).toHaveTextContent('EWRJFKLGA');
    });

    it('searches a ZIP or town as an area and names the query when nothing covers it', async () => {
        const user = setupUser();
        renderDialog();
        api.searchAgents.mockResolvedValue([]);
        await next(user);
        await user.clear(screen.getByLabelText('Find agents'));
        await user.type(screen.getByLabelText('Find agents'), '63101');
        await waitFor(() => expect(api.searchAgents).toHaveBeenCalledWith({airport: '', area: '63101'}, expect.anything()));
        expect(await screen.findByText(/No agents cover "63101"/)).toBeInTheDocument();
    });

    it('falls back to an area search when a three-letter query is a town, not an airport', async () => {
        const user = setupUser();
        api.searchAgents.mockImplementation(async search => (search.area === 'Rye' ? found : []));
        renderDialog();
        await next(user);
        await user.clear(screen.getByLabelText('Find agents'));
        await user.type(screen.getByLabelText('Find agents'), 'Rye');
        await waitFor(() => expect(api.searchAgents).toHaveBeenCalledWith({airport: '', area: 'Rye'}, expect.anything()));
        expect(api.searchAgents).toHaveBeenCalledWith({airport: 'RYE', area: ''}, expect.anything());
        expect(await screen.findAllByRole('option')).toHaveLength(2);
        expect(screen.getByText('2 agents found')).toBeInTheDocument();
    });

    it('Select shown only selects the agents on screen and says so', async () => {
        const user = setupUser();
        const many = Array.from({length: 12}, (_, i) => ({
            id: 100 + i, name: `Agent ${i}`, phone: '555', bookingEmail: 'a@b.test', airports: ['STL'], vehicleSizes: [], coverageAreas: [],
        }));
        api.searchAgents.mockResolvedValue(many);
        renderDialog();
        await next(user);
        await screen.findAllByRole('option');
        await user.click(screen.getByRole('button', {name: 'Select shown'}));
        expect(screen.getByText('10 selected')).toBeInTheDocument();
        expect(screen.queryByRole('button', {name: 'Select all'})).not.toBeInTheDocument();
    });

    it('says when the search fails and can retry', async () => {
        const user = setupUser();
        api.searchAgents.mockRejectedValueOnce({status: 503, statusText: 'x', message: 'Agent quote requests are unavailable right now.'});
        api.searchAgents.mockResolvedValue([]);
        renderDialog();
        await next(user);
        expect(await screen.findByText(/unavailable right now/i)).toBeInTheDocument();
        await user.click(screen.getByRole('button', {name: 'Try again'}));
        expect(await screen.findByText(/No agents cover "STL"/)).toBeInTheDocument();
    });

    it('keeps the search in session storage per job so it survives a reload', async () => {
        const user = setupUser();
        const first = renderWithMantine(<RequestAgentQuotesDialog {...baseProps()}/>, {withQueryClient: true});
        await next(user);
        await user.clear(screen.getByLabelText('Find agents'));
        await user.type(screen.getByLabelText('Find agents'), 'NYC');
        expect(sessionStorage.getItem(searchStorageKey(7, 'Delivery'))).toBe('"NYC"');
        first.unmount();

        renderWithMantine(<RequestAgentQuotesDialog {...baseProps()}/>, {withQueryClient: true});
        await next(user);
        expect(screen.getByLabelText('Find agents')).toHaveValue('NYC');
    });

    it('steps through Pickup then Delivery, checks the answers with a Change link per leg, and sends one request per leg', async () => {
        const user = setupUser();
        api.create.mockResolvedValueOnce({postingId: 9, agents: [{agentId: 1, quoteId: 11, emailQueued: true}]});
        api.create.mockResolvedValueOnce({postingId: 10, agents: [{agentId: 2, quoteId: 12, emailQueued: false, note: 'no email, phone only'}]});
        const props = renderDialog({initialLegs: ['Pickup', 'Delivery']});
        await next(user);

        expect(screen.getByText('Leg 1 of 2: Pickup')).toBeInTheDocument();
        expect(screen.getByLabelText(/Town/)).toHaveValue('Los Angeles');
        await user.click(await screen.findByRole('option', {name: /Alpha Freight/}));
        await next(user);

        expect(screen.getByText('Leg 2 of 2: Delivery')).toBeInTheDocument();
        expect(screen.getByLabelText(/Town/)).toHaveValue('St Louis');
        await user.click(await screen.findByRole('option', {name: /Bravo Cartage/}));
        await next(user, 'Review');

        expect(screen.getByText(/Check your answers/)).toBeInTheDocument();
        expect(within(screen.getByLabelText('Pickup summary')).getByText(/Los Angeles CA 90001/)).toBeInTheDocument();
        expect(within(screen.getByLabelText('Delivery summary')).getByText(/Bravo Cartage/)).toBeInTheDocument();

        await user.click(screen.getByRole('button', {name: 'Change Pickup'}));
        expect(screen.getByText('Leg 1 of 2: Pickup')).toBeInTheDocument();
        await user.clear(screen.getByLabelText(/Town/));
        await user.type(screen.getByLabelText(/Town/), 'Pasadena');
        await user.click(screen.getByRole('button', {name: 'Back to summary'}));
        expect(within(screen.getByLabelText('Pickup summary')).getByText(/Pasadena/)).toBeInTheDocument();

        await user.click(screen.getByRole('button', {name: /Send request/}));

        await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2));
        expect(api.create).toHaveBeenNthCalledWith(1, expect.objectContaining({
            jobId: 7, legType: 'Pickup', airportId: 41, town: 'Pasadena', postCode: '90001', pieces: 3, agentIds: [1],
        }));
        expect(api.create).toHaveBeenNthCalledWith(2, expect.objectContaining({
            legType: 'Delivery', airportId: 42, town: 'St Louis', postCode: '63101', agentIds: [2],
        }));
        expect(await screen.findByText(/Email queued/)).toBeInTheDocument();
        const bravo = screen.getByRole('listitem', {name: /Bravo Cartage/});
        expect(within(bravo).getByText(/no email, phone only/)).toBeInTheDocument();
        expect(props.showToast).toHaveBeenCalledWith(expect.stringContaining('2 agents'), 'success');
    });

    it('keeps the summary and only retries the legs not yet sent when one fails', async () => {
        const user = setupUser();
        api.create.mockResolvedValueOnce({postingId: 9, agents: [{agentId: 1, quoteId: 11, emailQueued: true}]});
        api.create.mockRejectedValueOnce({status: 503, statusText: 'x', message: 'Agent quote requests are unavailable right now.'});
        api.create.mockResolvedValueOnce({postingId: 10, agents: [{agentId: 1, quoteId: 12, emailQueued: true}]});
        renderDialog({initialLegs: ['Pickup', 'Delivery'], preselectedAgentIds: [1]});
        await next(user);
        await next(user);
        await next(user, 'Review');

        await user.click(screen.getByRole('button', {name: /Send request/}));
        expect(await screen.findByText(/unavailable right now/i)).toBeInTheDocument();
        expect(screen.getByText(/Check your answers/)).toBeInTheDocument();

        await user.click(screen.getByRole('button', {name: /Send request/}));
        await waitFor(() => expect(api.create).toHaveBeenCalledTimes(3));
        expect(api.create).toHaveBeenLastCalledWith(expect.objectContaining({legType: 'Delivery'}));
        expect(await screen.findAllByText(/Email queued/)).toHaveLength(2);
    });

    it("does not show the previous leg's preview while the next leg's preview is loading", async () => {
        const user = setupUser();
        api.preview.mockImplementation(input => (input.legType === 'Pickup'
            ? Promise.resolve({subject: 'Pickup subject', details: 'Pickup details'})
            : new Promise(() => undefined)));
        renderDialog({initialLegs: ['Pickup', 'Delivery'], preselectedAgentIds: [1]});
        await next(user);
        expect(await screen.findByText('Pickup subject')).toBeInTheDocument();

        await next(user);
        expect(screen.getByText('Leg 2 of 2: Delivery')).toBeInTheDocument();
        await waitFor(() => expect(api.preview).toHaveBeenCalledWith(expect.objectContaining({legType: 'Delivery'})));
        expect(screen.queryByText('Pickup subject')).not.toBeInTheDocument();
    });

    it('locks Change on a leg that was already sent after a partial failure', async () => {
        const user = setupUser();
        api.create.mockResolvedValueOnce({postingId: 9, agents: [{agentId: 1, quoteId: 11, emailQueued: true}]});
        api.create.mockRejectedValueOnce({status: 503, statusText: 'x', message: 'Agent quote requests are unavailable right now.'});
        renderDialog({initialLegs: ['Pickup', 'Delivery'], preselectedAgentIds: [1]});
        await next(user);
        await next(user);
        await next(user, 'Review');
        await user.click(screen.getByRole('button', {name: /Send request/}));

        expect(await screen.findByText(/unavailable right now/i)).toBeInTheDocument();
        expect(screen.getByRole('button', {name: 'Change Pickup'})).toBeDisabled();
        expect(screen.getByRole('button', {name: 'Change Delivery'})).toBeEnabled();
    });

    describe('when the create times out with a 504', () => {
        const timedOut = {status: 504, statusText: 'x', message: 'Refresh to see whether it went through.'};
        const posted = (postingId: number) => ({
            postingId, jobId: 7, legType: 'Delivery' as const, town: 'St Louis', state: 'MO', postCode: '63101',
            replies: [{
                quoteId: 11, agentId: 1, agentName: 'Alpha Freight', phone: '', bookingEmail: '', status: 'Requested' as const,
                note: '', isCheapest: false, isChosen: false,
            }],
        });

        it('marks the leg as sent and does not send it again when the posting exists', async () => {
            const user = setupUser();
            api.create.mockRejectedValue(timedOut);
            api.getLegs.mockResolvedValueOnce([]);
            api.getLegs.mockResolvedValue([posted(9)]);
            renderDialog({preselectedAgentIds: [1]});
            await next(user);
            await next(user, 'Review');
            await user.click(screen.getByRole('button', {name: /Send request/}));

            expect(await screen.findByText(/confirm in the replies view/i)).toBeInTheDocument();
            expect(screen.getByRole('listitem', {name: /Alpha Freight/})).toBeInTheDocument();
            expect(api.create).toHaveBeenCalledTimes(1);
            expect(screen.queryByRole('button', {name: /Send request/})).not.toBeInTheDocument();
        });

        it('says nothing was sent and allows a retry when no posting exists', async () => {
            const user = setupUser();
            api.create.mockRejectedValueOnce(timedOut);
            api.create.mockResolvedValueOnce({postingId: 9, agents: [{agentId: 1, quoteId: 11, emailQueued: true}]});
            api.getLegs.mockResolvedValue([]);
            renderDialog({preselectedAgentIds: [1]});
            await next(user);
            await next(user, 'Review');
            await user.click(screen.getByRole('button', {name: /Send request/}));

            expect(await screen.findByText(/nothing was sent/i)).toBeInTheDocument();
            await user.click(screen.getByRole('button', {name: /Send request/}));
            await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2));
            expect(await screen.findByText(/Email queued/)).toBeInTheDocument();
        });

        it('ignores a posting that already existed before this send', async () => {
            const user = setupUser();
            api.create.mockRejectedValueOnce(timedOut);
            api.getLegs.mockResolvedValue([posted(3)]);
            renderDialog({preselectedAgentIds: [1]});
            await next(user);
            await next(user, 'Review');
            await user.click(screen.getByRole('button', {name: /Send request/}));

            expect(await screen.findByText(/nothing was sent/i)).toBeInTheDocument();
        });
    });
});

function baseProps(): RequestAgentQuotesDialogProps {
    return {
        open: true, jobId: 7, jobNo: '12345', initialLegs: ['Delivery'], legDefaults, agents,
        onClose: vi.fn(), showToast: vi.fn(),
    };
}
