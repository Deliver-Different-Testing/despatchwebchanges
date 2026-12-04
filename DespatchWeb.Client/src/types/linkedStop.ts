export interface LinkedStop {
    stopNumber: number;
    jobId: number;
    jobNumber: string;
    address: string | null;
    status: number | null;
    milesAdded: number | null;
    milesAreManual?: boolean;
    /** Miles driver pay is worked from; null means the same as the billed miles. */
    driverPayDistance?: number | null;
    baseAmount?: number | null;
    milesAmount?: number | null;
    fuelAmount?: number | null;
    totalAmount?: number | null;
}

export type StopMilesTarget = 'billed' | 'driverPay';
