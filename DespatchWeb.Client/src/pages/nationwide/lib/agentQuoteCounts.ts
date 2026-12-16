import type {AgentQuoteLeg} from '../../../types/agentQuoteRequests';

/** Quotes per agent: only replies with a price count, so "Can't cover" and unanswered requests do not. */
export const countPricedQuotes = (legs: AgentQuoteLeg[] | undefined): Record<number, number> => {
    const counts: Record<number, number> = {};
    for (const reply of legs?.flatMap(leg => leg.replies) ?? []) {
        if (reply.price != null) counts[reply.agentId] = (counts[reply.agentId] ?? 0) + 1;
    }
    return counts;
};
