import type {AgentQuoteStatus, QuoteLegType} from '../../../types/agentQuoteRequests';

export const STATUS_LABELS: Record<AgentQuoteStatus, string> = {
    Requested: 'Requested',
    Submitted: 'Replied',
    DeclinedByAgent: "Can't cover",
    Accepted: 'Chosen',
    Declined: 'Not chosen',
};

export const LEG_LABELS: Record<QuoteLegType, string> = {
    Pickup: 'Pickup',
    Delivery: 'Delivery',
    DoorToDoor: 'Door to door',
};

/** A reply the dispatcher can pick: the agent named a price and it is not already the choice. */
export const canChoose = (status: AgentQuoteStatus, price: number | null | undefined): boolean =>
    price != null && (status === 'Submitted' || status === 'Declined');

export const canEnterReply = (status: AgentQuoteStatus): boolean =>
    status === 'Requested' || status === 'Submitted' || status === 'DeclinedByAgent';
