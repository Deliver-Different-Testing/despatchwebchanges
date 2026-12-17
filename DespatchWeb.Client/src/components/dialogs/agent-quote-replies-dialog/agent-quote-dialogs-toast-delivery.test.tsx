import {screen, waitFor} from '@testing-library/react';
import {setupUser} from '../../../test/utils/setupUser';
import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import {openAgentQuoteRepliesDialog} from './agent-quote-replies-dialog-react.module';
import {openRequestAgentQuotesDialog} from '../request-agent-quotes-dialog/request-agent-quotes-dialog-react.module';

vi.mock('../../../api/agentQuoteRequestsApi', () => ({
    agentQuoteRequestsApi: {
        getLegs: vi.fn(), choose: vi.fn(), unchoose: vi.fn(), enterReply: vi.fn(), preview: vi.fn(), create: vi.fn(), searchAgents: vi.fn(),
    },
}));
const api = vi.mocked(agentQuoteRequestsApi);

const toastService = () => ({showToast: vi.fn(), showLoadingToast: vi.fn()}) as unknown as Parameters<typeof openAgentQuoteRepliesDialog>[1] & {showToast: ReturnType<typeof vi.fn>};

describe('agent quote dialogs deliver toasts through the page showToast', () => {
    beforeEach(() => vi.clearAllMocks());

    it('the replies dialog toasts through the service it was opened with', async () => {
        const user = setupUser();
        api.getLegs.mockResolvedValue([{
            postingId: 10, jobId: 7, legType: 'Delivery', town: 'St Louis', state: 'MO', postCode: '63101',
            replies: [{quoteId: 1, agentId: 1, agentName: 'Alpha Freight', phone: '', bookingEmail: '', status: 'Submitted', price: 150, note: '', isCheapest: true, isChosen: false}],
        }]);
        api.choose.mockResolvedValue(undefined);
        const service = toastService();
        void openAgentQuoteRepliesDialog({jobId: 7, jobNo: '12345'}, service);

        await user.click(await screen.findByRole('button', {name: /Choose Alpha Freight/}));

        await waitFor(() => expect(service!.showToast).toHaveBeenCalledWith(
            expect.stringContaining('Chose Alpha Freight'), 'success', expect.objectContaining({label: 'Undo'})));
    });

    it('the request dialog toasts through the service it was opened with', async () => {
        const user = setupUser();
        api.preview.mockResolvedValue({subject: 's', details: 'd'});
        api.searchAgents.mockResolvedValue([]);
        api.create.mockResolvedValue({postingId: 9, agents: [{agentId: 1, quoteId: 11, emailQueued: true}]});
        api.getLegs.mockResolvedValue([]);
        const service = toastService();
        void openRequestAgentQuotesDialog({
            jobId: 7, jobNo: '12345', initialLegs: ['Delivery'],
            legDefaults: {Delivery: {airportId: 42, airportLabel: 'STL', town: 'St Louis', state: 'MO', postCode: '63101'}},
            agents: [{agentId: 1, agentName: 'Alpha Freight', phone: '1', email: 'a@b.test'}], preselectedAgentIds: [1],
        }, service);

        await user.click(await screen.findByRole('button', {name: 'Next'}));
        await user.click(await screen.findByRole('button', {name: 'Review'}));
        await user.click(await screen.findByRole('button', {name: /Send request/}));

        await waitFor(() => expect(service!.showToast).toHaveBeenCalledWith(expect.stringContaining('1 agent'), 'success', undefined));
    });
});
