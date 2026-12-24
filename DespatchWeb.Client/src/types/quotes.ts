export type QuoteState = 'Open' | 'Expired' | 'Voided' | 'Accepted';

export interface QuoteRow {
    jobId: number;
    jobNumber: string;
    clientId: number | null;
    clientName: string | null;
    fromAddress: string | null;
    toAddress: string | null;
    service: string | null;
    bookedBy: string | null;
    quotedAmount: number;
    currentAmount: number | null;
    source: string;
    createdUtc: string;
    expiresUtc: string;
    sentUtc: string | null;
    sentTo: string | null;
    voidedUtc: string | null;
    voidReason: string | null;
    pricedToZipCentre: boolean;
    state: QuoteState;
}

export interface QuoteDetail {
    quote: QuoteRow;
    items: {quantity: number | null; weight: number | null; notes: string | null}[];
    breakdown: {id: number; isCustom: boolean; name: string; amount: number}[];
    canAddCustomCharge: boolean;
}

export interface QuoteListRequest {
    showExpired: boolean;
    search?: string;
}

export interface QuoteAcceptRequest {
    jobId: number;
    orderNumber: string | null;
    readyNow: boolean;
    readyDateTime: string | null;
}

export type AddressCheckOutcome = 'PriceStands' | 'RepriceRequired' | 'Repriced';

export interface QuoteAddressCheck {
    success: boolean;
    message?: string | null;
    outcome: AddressCheckOutcome | '';
    pickupMiles: number | null;
    deliveryMiles: number | null;
    toleranceMiles: number;
}

export interface QuoteResult {
    success: boolean;
    message?: string | null;
    jobId: number;
    state: string;
    expiresUtc?: string | null;
}
