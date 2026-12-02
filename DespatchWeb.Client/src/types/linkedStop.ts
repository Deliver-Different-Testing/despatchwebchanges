export interface LinkedStop {
    stopNumber: number;
    jobId: number;
    jobNumber: string;
    address: string | null;
    status: number | null;
    milesAdded: number | null;
}
