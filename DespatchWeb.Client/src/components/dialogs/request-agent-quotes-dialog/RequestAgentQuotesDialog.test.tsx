import React from 'react';
import {screen, waitFor, within} from '@testing-library/react';
import {setupUser} from '../../../test/utils/setupUser';
import {renderWithMantine} from '../../../test/utils';
import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import {RequestAgentQuotesDialog, type RequestAgentQuotesDialogProps} from './RequestAgentQuotesDialog';

vi.mock('../../../api/agentQuoteRequestsApi', () => ({
    agentQuoteRequestsApi: {getLegs: vi.fn(), choose: vi.fn(), enterReply: vi.fn(), preview: vi.fn(), create: vi.fn()},
}));
const api = vi.mocked(agentQuoteRequestsApi);

const agents = [
    {agentId: 1, agentName: 'Alpha Freight', phone: '555-0101', email: 'book@alpha.test'},
    {agentId: 2, agentName: 'Bravo Cartage', phone: '555-0202', email: ''},
];

function renderDialog(over: Partial<RequestAgentQuotesDialogProps> = {}) {
    const props: RequestAgentQuotesDialogProps = {
        open: true, jobId: 7, jobNo: '12345', legType: 'Delivery', airportId: 42, airportLabel: 'STL',
        agents, defaults: {town: 'St Louis', postCode: '63101', pieces: 3}, onClose: vi.fn(), showToast: vi.fn(), ...over,
    };
    renderWithMantine(<RequestAgentQuotesDialog {...props}/>, {withQueryClient: true});
    return props;
}

describe('RequestAgentQuotesDialog', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        api.preview.mockResolvedValue({subject: 'Quote request: St Louis 63101', details: 'Town: St Louis\nPieces: 3'});
    });

    it('shows the job, leg and airport and the prefilled fields', () => {
        renderDialog();
        expect(screen.getByText(/Job 12345/)).toBeInTheDocument();
        expect(screen.getByRole('radio', {name: 'Delivery'})).toBeChecked();
        expect(screen.getByText(/STL/)).toBeInTheDocument();
        expect(screen.getByLabelText(/Town/)).toHaveValue('St Louis');
        expect(screen.getByLabelText(/ZIP/)).toHaveValue('63101');
        expect(screen.getByLabelText('Pieces')).toHaveValue('3');
    });

    it('marks agents without a booking email as phone only', () => {
        renderDialog();
        expect(screen.getByRole('checkbox', {name: /Bravo Cartage/})).toBeInTheDocument();
        expect(screen.getByText(/no email, phone only/i)).toBeInTheDocument();
    });

    it('previews exactly what the preview endpoint returns and says what is never sent', async () => {
        renderDialog();
        const region = await screen.findByRole('region', {name: 'What agents will see'});
        expect(await within(region).findByText('Quote request: St Louis 63101')).toBeInTheDocument();
        expect(within(region).getByText(/Pieces: 3/)).toBeInTheDocument();
        expect(screen.getByText(/never sent/i)).toBeInTheDocument();
        expect(api.preview).toHaveBeenCalledWith(expect.objectContaining({jobId: 7, legType: 'Delivery', airportId: 42, town: 'St Louis'}));
    });

    it('keeps Send disabled until an agent is ticked', async () => {
        const user = setupUser();
        renderDialog();
        const send = screen.getByRole('button', {name: /Send request/});
        expect(send).toBeDisabled();
        await user.click(screen.getByRole('checkbox', {name: /Alpha Freight/}));
        expect(send).toBeEnabled();
    });

    it('sends to the ticked agents and lists each agent result note', async () => {
        const user = setupUser();
        api.create.mockResolvedValue({postingId: 9, agents: [
            {agentId: 1, quoteId: 11, emailQueued: true},
            {agentId: 2, quoteId: 12, emailQueued: false, note: 'no email, phone only'},
        ]});
        const props = renderDialog();
        await user.click(screen.getByRole('checkbox', {name: /Alpha Freight/}));
        await user.click(screen.getByRole('checkbox', {name: /Bravo Cartage/}));
        await user.type(screen.getByLabelText('Note to agents'), 'Tail lift needed');
        await user.click(screen.getByRole('button', {name: /Send request/}));

        await waitFor(() => expect(api.create).toHaveBeenCalledWith(expect.objectContaining({
            jobId: 7, legType: 'Delivery', airportId: 42, town: 'St Louis', postCode: '63101',
            pieces: 3, note: 'Tail lift needed', agentIds: [1, 2],
        })));
        expect(await screen.findByText(/Email queued/)).toBeInTheDocument();
        const bravo = screen.getByRole('listitem', {name: /Bravo Cartage/});
        expect(within(bravo).getByText(/no email, phone only/)).toBeInTheDocument();
        expect(props.showToast).toHaveBeenCalledWith(expect.stringContaining('2 agents'), 'success');
    });

    it('explains a 503 as unavailable and keeps the form', async () => {
        const user = setupUser();
        api.create.mockRejectedValue({status: 503, statusText: 'x', message: 'Agent quote requests are unavailable right now.'});
        renderDialog();
        await user.click(screen.getByRole('checkbox', {name: /Alpha Freight/}));
        await user.click(screen.getByRole('button', {name: /Send request/}));
        expect(await screen.findByText(/unavailable right now/i)).toBeInTheDocument();
        expect(screen.getByLabelText(/Town/)).toBeInTheDocument();
    });
});
