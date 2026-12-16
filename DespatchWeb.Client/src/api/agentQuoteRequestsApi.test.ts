import {agentQuoteRequestsApi} from './agentQuoteRequestsApi';
import {apiClient} from './client';

vi.mock('./client', () => ({apiClient: {get: vi.fn(), post: vi.fn(), put: vi.fn()}}));

const input = {jobId: 7, legType: 'Delivery' as const, town: 'St Louis', postCode: '63101', agentIds: [1, 2]};

describe('agentQuoteRequestsApi', () => {
    beforeEach(() => vi.clearAllMocks());

    it('previews what agents will see', async () => {
        vi.mocked(apiClient.post).mockResolvedValue({subject: 'S', details: 'D'});
        await expect(agentQuoteRequestsApi.preview(input)).resolves.toEqual({subject: 'S', details: 'D'});
        expect(apiClient.post).toHaveBeenCalledWith('api/agent-quote-requests/preview', input, undefined);
    });

    it('creates a request and unwraps the result', async () => {
        vi.mocked(apiClient.post).mockResolvedValue({result: {postingId: 3, agents: []}});
        await expect(agentQuoteRequestsApi.create(input)).resolves.toEqual({postingId: 3, agents: []});
        expect(apiClient.post).toHaveBeenCalledWith('api/agent-quote-requests', input, undefined);
    });

    it('throws when the create response carries no result', async () => {
        vi.mocked(apiClient.post).mockResolvedValue({});
        await expect(agentQuoteRequestsApi.create(input)).rejects.toThrow(/no result/i);
    });

    it('lists the legs for a job', async () => {
        vi.mocked(apiClient.get).mockResolvedValue({legs: [{postingId: 1}]});
        await expect(agentQuoteRequestsApi.getLegs(7)).resolves.toEqual([{postingId: 1}]);
        expect(apiClient.get).toHaveBeenCalledWith('api/agent-quote-requests', {jobId: 7}, undefined);
    });

    it('chooses and enters replies', async () => {
        await agentQuoteRequestsApi.choose(9);
        expect(apiClient.post).toHaveBeenCalledWith('api/agent-quote-requests/9/choose', undefined, undefined);
        await agentQuoteRequestsApi.enterReply(9, {price: 120, note: 'phone'});
        expect(apiClient.put).toHaveBeenCalledWith('api/agent-quote-requests/9/reply', {price: 120, note: 'phone'}, undefined);
    });
});
