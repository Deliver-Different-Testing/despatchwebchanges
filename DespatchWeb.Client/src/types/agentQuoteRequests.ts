export type QuoteLegType = 'Pickup' | 'Delivery' | 'DoorToDoor';

export type AgentQuoteStatus = 'Requested' | 'Submitted' | 'DeclinedByAgent' | 'Accepted' | 'Declined';

export interface AgentQuoteRequestInput {
    jobId: number;
    legType: QuoteLegType;
    airportId?: number | null;
    town: string;
    state?: string | null;
    postCode: string;
    pieces?: number | null;
    weight?: string | null;
    vehicleSize?: string | null;
    jobDate?: string | null;
    timeWindow?: string | null;
    note?: string | null;
    agentIds: number[];
}

export interface AgentQuotePreview {
    subject: string;
    details: string;
}

export interface AgentQuoteSendResult {
    agentId: number;
    quoteId: number;
    emailQueued: boolean;
    note?: string | null;
}

export interface AgentQuoteRequestResult {
    postingId: number;
    agents: AgentQuoteSendResult[];
}

export interface AgentQuoteReply {
    quoteId: number;
    agentId: number;
    agentName: string;
    phone: string;
    bookingEmail: string;
    status: AgentQuoteStatus;
    price?: number | null;
    note: string;
    repliedUtc?: string | null;
    enteredBy?: string | null;
    isCheapest: boolean;
    isChosen: boolean;
}

export interface AgentQuoteLeg {
    postingId: number;
    jobId: number;
    legType: QuoteLegType;
    airportId?: number | null;
    town: string;
    state: string;
    postCode: string;
    replies: AgentQuoteReply[];
}

export interface AgentQuoteLegsResponse {
    legs: AgentQuoteLeg[];
}

export interface AgentQuoteRequestResponse {
    result?: AgentQuoteRequestResult | null;
}

export interface EnterAgentReplyInput {
    price: number;
    note?: string | null;
}

export interface AgentSearchParams {
    airport?: string;
    area?: string;
}

export interface AgentSearchResult {
    id: number;
    name: string;
    phone: string;
    bookingEmail: string;
    airports: string[];
    vehicleSizes: string[];
    coverageAreas: string[];
}
