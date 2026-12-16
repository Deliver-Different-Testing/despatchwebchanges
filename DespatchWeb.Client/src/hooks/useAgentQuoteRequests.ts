import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query';
import {queryKeys} from '../api';
import {agentQuoteRequestsApi} from '../api/agentQuoteRequestsApi';
import type {AgentQuoteLeg, AgentQuoteRequestInput, EnterAgentReplyInput} from '../types/agentQuoteRequests';

/** Late replies arrive by email, so an open panel re-checks on this interval. */
const REPLY_POLL_MS = 30_000;

export function useAgentQuoteLegs(jobId: number | undefined, options?: {enabled?: boolean; poll?: boolean}) {
    return useQuery<AgentQuoteLeg[], Error>({
        queryKey: queryKeys.agentQuoteRequests.legs(jobId ?? 0),
        queryFn: ({signal}) => agentQuoteRequestsApi.getLegs(jobId!, {signal}),
        enabled: !!jobId && (options?.enabled ?? true),
        refetchInterval: options?.poll ? REPLY_POLL_MS : false,
    });
}

export function usePreviewAgentQuoteRequest() {
    return useMutation({mutationFn: (input: AgentQuoteRequestInput) => agentQuoteRequestsApi.preview(input)});
}

export function useCreateAgentQuoteRequest() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (input: AgentQuoteRequestInput) => agentQuoteRequestsApi.create(input),
        onSuccess: () => queryClient.invalidateQueries({queryKey: queryKeys.agentQuoteRequests.all}),
    });
}

export function useChooseAgentQuote(jobId?: number) {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (quoteId: number) => agentQuoteRequestsApi.choose(quoteId),
        onSuccess: () => queryClient.invalidateQueries({
            queryKey: jobId ? queryKeys.agentQuoteRequests.legs(jobId) : queryKeys.agentQuoteRequests.all,
        }),
    });
}

export function useEnterAgentQuoteReply(jobId?: number) {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: ({quoteId, ...reply}: EnterAgentReplyInput & {quoteId: number}) =>
            agentQuoteRequestsApi.enterReply(quoteId, reply),
        onSuccess: () => queryClient.invalidateQueries({
            queryKey: jobId ? queryKeys.agentQuoteRequests.legs(jobId) : queryKeys.agentQuoteRequests.all,
        }),
    });
}
