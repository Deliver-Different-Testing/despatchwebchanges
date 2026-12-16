import type {AddressViewModel} from './address';

/** What the Return to sender drawer opens with: the outbound's values, swapped and ready to check. */
export interface ReturnJobDraft {
    jobId: number;
    jobNumber: string;
    clientId: number | null;
    accountName: string | null;
    contactId: number | null;
    contactName: string | null;
    from: AddressViewModel;
    to: AddressViewModel;
    speedId: number | null;
    vehicleSizeId: number | null;
    parcelSummary: string;
    refA: string | null;
    refB: string | null;
    depotName: string | null;
    depot: AddressViewModel | null;
    /** Why this job cannot be returned, or null when it can. */
    ineligible: string | null;
}

/** Every field is optional: a missing value means "use the outbound's". */
export interface ReturnJobRequest {
    speedId?: number;
    vehicleSizeId?: number;
    from?: AddressViewModel;
    to?: AddressViewModel;
    readyTime?: string;
    contactId?: number;
    refA?: string;
    refB?: string;
    idempotencyKey?: string;
}

export interface ReturnJobResult {
    jobId: number;
    jobNumber: string;
    amount: number | null;
    /** The return exists but could not be priced; the dispatcher reprices it. */
    rateFailed: boolean;
    /** Set when the return exists but a later step failed; the dispatcher should check the job. */
    message?: string | null;
}
