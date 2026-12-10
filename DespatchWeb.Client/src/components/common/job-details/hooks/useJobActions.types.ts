import type {IJob, IAddressViewModel, UpdatePodDetailsRequest} from '../JobDetails.types';

export interface UseJobActionsOptions {
    job: IJob | undefined;
    isRecurringJob: boolean;
    isUsCustomer: boolean;
    /** Logged-in network partner: Pricing opens their pay (view-only), never the tenant's breakdown. */
    isNetworkPartner?: boolean;
    showToast: (message: string, type: 'success' | 'error' | 'warning' | 'info') => void;
    updateField: (args: {job: IJob; field: string; value: unknown; isRecurring: boolean; timezone?: string}) => Promise<unknown>;
    updateAddress: (args: {job: IJob; address: IAddressViewModel; isDelivery: boolean}) => Promise<unknown>;
    updatePod: (data: UpdatePodDetailsRequest) => Promise<unknown>;
    dispatchJob: (args: {job: IJob; courierId: number}) => Promise<unknown>;
    refreshAndNotify: () => Promise<void>;
    invalidateJobLists: () => Promise<void[]>;
    invalidatePhotos: () => Promise<void>;
    checkForRateChange: (job: IJob) => Promise<void>;
    /** Batch price probe run after a date cascade, over every job that actually moved. */
    checkForRateChanges: (jobIds: number[]) => Promise<void>;
    invalidateAllJobDetails: () => Promise<void>;
    relatedJobs: IJob[];
    onStatusChange?: (statusId: number) => void;
    /**
     * Open the inter-tenant change-request dialog for the current partner job.
     * Called from action handlers that know the inline edit will be rejected
     * by the partner-job gate (e.g. Pricing). The field name must match a
     * value in JobChangeRequestDialog.FIELD_OPTIONS — typically one of
     * 'PartnerAgreedRate', 'Quantity', 'Speed'.
     *
     * Pass `locked` when the new value was already captured via the main
     * edit dialog so the change-request dialog renders the field + value as
     * a read-only summary and the user only fills in the reason.
     */
    onRequestPartnerChange?: (field: string, initialValue?: string, locked?: boolean) => void;
    /**
     * Open the change-paid-courier flow for an archived job. The dispatch/allocate
     * path only touches live rows, so the courier click routes here instead of the
     * dispatch dialog when the job is archived.
     */
    onChangeArchivedCourier?: (job: {id: number; jobNo: string}) => void;
    /**
     * Switch the Job Details panel to another job in the same family (e.g. the
     * "view parent breakdown" link a split child's Price Breakdown shows).
     */
    onNavigateToJob?: (jobId: number) => void;
}
