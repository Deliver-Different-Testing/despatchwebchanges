import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';

/**
 * The price the dispatcher chose for this agent in the quote panel, or null when there is none or the quote service
 * can't be read. Assign re-reads it on the server, so a failed read here only means no "agreed" notice is shown.
 */
export async function findAgreedPrice(jobId: number, agentId: number): Promise<number | null> {
    try {
        const legs = await agentQuoteRequestsApi.getLegs(jobId);
        const chosen = legs
            .flatMap(l => l.replies)
            .find(r => r.isChosen && r.agentId === agentId && (r.price ?? 0) > 0);
        return chosen?.price ?? null;
    } catch {
        return null;
    }
}
