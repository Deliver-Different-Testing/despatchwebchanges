import {apiClient} from './client';
import type {RequestOptions} from './requestOptions';
import type {
    AgentQuoteLeg,
    AgentQuoteLegsResponse,
    AgentQuotePreview,
    AgentQuoteRequestInput,
    AgentQuoteRequestResponse,
    AgentQuoteRequestResult,
    AgentSearchParams,
    AgentSearchResult,
    EnterAgentReplyInput,
} from '../types/agentQuoteRequests';

const BASE = 'api/agent-quote-requests';

export const agentQuoteRequestsApi = {
    preview(input: AgentQuoteRequestInput, options?: RequestOptions): Promise<AgentQuotePreview> {
        return apiClient.post<AgentQuotePreview>(`${BASE}/preview`, input, options);
    },

    async create(input: AgentQuoteRequestInput, options?: RequestOptions): Promise<AgentQuoteRequestResult> {
        const response = await apiClient.post<AgentQuoteRequestResponse>(BASE, input, options);
        if (!response?.result) throw new Error('The quote service returned no result.');
        return response.result;
    },

    async getLegs(jobId: number, options?: RequestOptions): Promise<AgentQuoteLeg[]> {
        const response = await apiClient.get<AgentQuoteLegsResponse>(BASE, {jobId}, options);
        return response?.legs ?? [];
    },

    /** Marks the reply as the agreed price. It does not assign the agent or write a cost. */
    async choose(quoteId: number, jobId: number, options?: RequestOptions): Promise<void> {
        await apiClient.post(`${BASE}/${quoteId}/choose?jobId=${jobId}`, undefined, options);
    },

    /** Clears a choice: the chosen reply and the siblings Choose declined go back to replied. */
    async unchoose(quoteId: number, jobId: number, options?: RequestOptions): Promise<void> {
        await apiClient.post(`${BASE}/${quoteId}/unchoose?jobId=${jobId}`, undefined, options);
    },

    async searchAgents(search: AgentSearchParams, options?: RequestOptions): Promise<AgentSearchResult[]> {
        const params: Record<string, string> = {};
        if (search.airport) params.airport = search.airport;
        if (search.area) params.area = search.area;
        const response = await apiClient.get<AgentSearchResult[]>(`${BASE}/agents`, params, options);
        return response ?? [];
    },

    async enterReply(quoteId: number, reply: EnterAgentReplyInput, options?: RequestOptions): Promise<void> {
        await apiClient.put(`${BASE}/${quoteId}/reply`, reply, options);
    },
};
