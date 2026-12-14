export interface PriceBreakdown {
    chargeId: number;
    name: string;
    amount: number;
    jobId?: number;
    prebookJobId?: number;
    costAmount?: number;
    childJobId?: number;
    isArchived?: boolean;
    reason?: string;
    /** A distance-rule charge the user can choose to keep off the job when deleting its line. */
    canSuppressRule?: boolean;
}

export interface CreatePriceBreakdownRequest {
    name: string;
    amount: number;
    costAmount?: number;
    jobId?: number;
    prebookJobId?: number;
    childJobId?: number;
    isArchived?: boolean;
    reason?: string;
}

export interface DeletePriceBreakdownRequest {
    chargeId: number;
    jobId: number;
    isArchived?: boolean;
    reason?: string;
    suppressRuleCharge?: boolean;
}

export interface SuggestedFuelCharge {
    fuelChargeAmount: number;
    fuelCostAmount: number;
}