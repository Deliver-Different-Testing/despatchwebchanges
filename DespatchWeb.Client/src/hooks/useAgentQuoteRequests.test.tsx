import {renderHook, waitFor, act} from '@testing-library/react';
import {QueryClient} from '@tanstack/react-query';
import {agentQuoteRequestsApi} from '../api/agentQuoteRequestsApi';
import {createQueryWrapper, createTestQueryClient} from '../test/utils';
import {
    useAgentQuoteLegs,
    useChooseAgentQuote,
    useCreateAgentQuoteRequest,
    useAgentSearch,
    useEnterAgentQuoteReply,
    useUnchooseAgentQuote,
} from './useAgentQuoteRequests';

vi.mock('../api/agentQuoteRequestsApi', () => ({
    agentQuoteRequestsApi: {
        preview: vi.fn(), create: vi.fn(), getLegs: vi.fn(), choose: vi.fn(), unchoose: vi.fn(), searchAgents: vi.fn(), enterReply: vi.fn(),
    },
}));
const api = vi.mocked(agentQuoteRequestsApi);

describe('useAgentQuoteRequests', () => {
    let client: QueryClient;
    beforeEach(() => {
        vi.clearAllMocks();
        client = createTestQueryClient();
    });

    it('loads legs for a job', async () => {
        api.getLegs.mockResolvedValue([{postingId: 1}] as never);
        const {result} = renderHook(() => useAgentQuoteLegs(7), {wrapper: createQueryWrapper(client)});
        await waitFor(() => expect(result.current.data).toEqual([{postingId: 1}]));
        expect(api.getLegs).toHaveBeenCalledWith(7, expect.anything());
    });

    it('searches agents once there is an airport or area', async () => {
        api.searchAgents.mockResolvedValue([{id: 1}] as never);
        const {result} = renderHook(() => useAgentSearch({airport: 'LAX'}), {wrapper: createQueryWrapper(client)});
        await waitFor(() => expect(result.current.data).toEqual([{id: 1}]));
        expect(api.searchAgents).toHaveBeenCalledWith({airport: 'LAX', area: ''}, expect.anything());
    });

    it('does not search an empty query', () => {
        renderHook(() => useAgentSearch({}), {wrapper: createQueryWrapper(client)});
        expect(api.searchAgents).not.toHaveBeenCalled();
    });

    it('does not load without a job id', () => {
        renderHook(() => useAgentQuoteLegs(undefined), {wrapper: createQueryWrapper(client)});
        expect(api.getLegs).not.toHaveBeenCalled();
    });

    it.each([
        ['create', () => useCreateAgentQuoteRequest(), () => api.create.mockResolvedValue({postingId: 1, agents: []}), {jobId: 7}],
        ['choose', () => useChooseAgentQuote(7), () => api.choose.mockResolvedValue(undefined), 5],
        ['unchoose', () => useUnchooseAgentQuote(7), () => api.unchoose.mockResolvedValue(undefined), 5],
        ['enterReply', () => useEnterAgentQuoteReply(7), () => api.enterReply.mockResolvedValue(undefined), {quoteId: 5, price: 10}],
    ])('%s refreshes the job legs', async (_name, useHook, arrange, vars) => {
        arrange();
        const spy = vi.spyOn(client, 'invalidateQueries');
        const {result} = renderHook(() => useHook() as {mutateAsync: (v: unknown) => Promise<unknown>}, {wrapper: createQueryWrapper(client)});
        await act(async () => { await result.current.mutateAsync(vars); });
        const keys = spy.mock.calls.map(([filters]) => (filters as {queryKey: (string | number)[]}).queryKey);
        expect(keys.some(key => key[0] === 'agentQuoteRequests' && (key.length === 1 || key[2] === 7))).toBe(true);
    });
});
