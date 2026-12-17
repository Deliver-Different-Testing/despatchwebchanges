/**
 * Job Detail API Service
 *
 * HTTP client methods for job detail CRUD operations.
 * Replaces the AngularJS DispatchCoreService methods used by job-details.component.ts.
 */

import {apiClient, downloadBlob} from './client';
import type {
    IJobGroupDto,
    ISuggestion,
    ISpeedColour,
    InternalStatus,
    IAddressViewModel,
} from '../types/interfaces/job.interface';
import type {Is3PhotoInfo} from '../types/interfaces/aws.interfaces';
import type {UpdatePodDetailsRequest} from '../types/interfaces/requests.interfaces';
import type {JobFile} from '../components/dialogs/job-file-upload-dialog/types';
import {formatDateForApi} from '../utils/dateUtils';
import {assertValidS3Key, assertValidDownloadFileName} from '../utils/fileValidation';
import type {Dayjs} from 'dayjs';
import dayjs from 'dayjs';
import {type RequestOptions} from "./requestOptions";

// ── Job Detail Fetching ─────────────────────────────────────────────

export function getJobDetail(jobId: number, options?: RequestOptions): Promise<IJobGroupDto> {
    return apiClient.get<IJobGroupDto>('job/Detail', {jobId}, options);
}

export function getRecurringJobDetail(jobId: number, options?: RequestOptions): Promise<IJobGroupDto> {
    return apiClient.get<IJobGroupDto>('job/RecurringJobDetail', {jobId}, options);
}

export function getBulkJobDetail(bulkJobId: number, options?: RequestOptions): Promise<IJobGroupDto> {
    return apiClient.get<IJobGroupDto>('/Job/BulkDetail', {bulkJobId}, options);
}

// ── Job Updates ─────────────────────────────────────────────────────

/**
 * Response shape from /Job/UpdateJob and /Job/UpdateNote. For non-partner jobs the
 * backend returns an empty 200 (all fields undefined). For partner jobs it returns
 * one of:
 *   - `{ applied: true, requestId }` — Auto field synced on both sides via change request.
 *   - `{ pending: true, requestId }` — Manual field queued for the partner's approval (202).
 *   - 400 with `{ message }` — field not supported on partner jobs in this version.
 */
export interface JobUpdateResponse {
    applied?: boolean;
    pending?: boolean;
    requestId?: number;
    message?: string;
    /** Date edits report which jobs actually moved — the parent plus any cascaded children. */
    updatedJobIds?: number[];
    /** Children the cascade could not write; the parent's own edit still succeeded. */
    failedJobIds?: number[];
    /** The cascade threw as a whole. The parent was still updated. */
    cascadeFailed?: boolean;
}

export function updateJobDetail(
    jobId: number,
    field: string,
    value: unknown,
    isRecurring = false,
    timezone?: string,
    options?: {cascadeToChildren?: boolean}
): Promise<JobUpdateResponse> {
    let processedValue = value;
    if (value instanceof Date || dayjs.isDayjs(value as Dayjs)) {
        processedValue = formatDateForApi(value as Date | Dayjs, timezone);
    }

    const url = isRecurring ? 'job/UpdateRecurringJob' : 'job/UpdateJob';
    return apiClient.post<JobUpdateResponse>(url, null, {
        params: {
            jobId,
            field,
            value: processedValue,
            isRecurring,
            ...(options?.cascadeToChildren ? {cascadeToChildren: true} : {}),
        },
    });
}

// ── Date cascade ────────────────────────────────────────────────────

export interface DateCascadeFamilyMember {
    jobId: number;
    jobNo: string | null;
    date: string | null;
    time: string | null;
    amount: number | null;
    ratedManually: boolean;
    locked: boolean;
    isPartnerJob: boolean;
    /** False for locked/partner legs — listed in the dialog but never written to. */
    cascadable: boolean;
}

export interface DateCascadeFamily {
    relationshipTypeId: number | null;
    members: DateCascadeFamilyMember[];
}

/**
 * The linked jobs a date change on this job could move. Backed by the same predicate the
 * write path uses, so the list the user approves is the list that actually gets written.
 */
export function getFamilyForDateChange(jobId: number): Promise<DateCascadeFamily> {
    return apiClient.get<DateCascadeFamily>('job/GetFamilyForDateChange', {jobId});
}

/**
 * Atomically save a recurring booking's route airports + saved flight number.
 * The push-to-live flight auto-assign only picks up bookings with both airports
 * set, so the "add flight" flow writes all three together via this dedicated
 * endpoint rather than three UpdateRecurringJob calls.
 */
export function saveRecurringFlight(
    jobId: number,
    fromAirportId: number,
    toAirportId: number,
    flightNumber: string
): Promise<void> {
    return apiClient.post<void>('job/SaveRecurringFlight', null, {
        params: {jobId, fromAirportId, toAirportId, flightNumber},
    });
}

export function updateBulkJobDetail(
    bulkJobId: number,
    field: string,
    value: unknown,
    timezone?: string
): Promise<void> {
    let processedValue = value;
    if (value instanceof Date || dayjs.isDayjs(value as Dayjs)) {
        processedValue = formatDateForApi(value as Date | Dayjs, timezone);
    }

    return apiClient.post('job/UpdateBulkJob', null, {
        params: {bulkJobId, field, value: processedValue},
    });
}

// ── Address Updates ─────────────────────────────────────────────────

function getAddressEndpoint(prebook: boolean, addressType: 'pickup' | 'delivery'): string {
    const prefix = prebook ? 'Booking' : '';
    const suffix = addressType === 'pickup' ? 'PickupAddress' : 'DeliveryAddress';
    return `job/Update${prefix}${suffix}`;
}

export function updatePickupAddress(
    jobId: number,
    prebook: boolean,
    address: IAddressViewModel
): Promise<JobUpdateResponse> {
    return apiClient.post<JobUpdateResponse>(getAddressEndpoint(prebook, 'pickup'), {jobId, address});
}

export function updateDeliveryAddress(
    jobId: number,
    prebook: boolean,
    address: IAddressViewModel
): Promise<JobUpdateResponse> {
    return apiClient.post<JobUpdateResponse>(getAddressEndpoint(prebook, 'delivery'), {jobId, address});
}

export function updateBulkJobAddress(
    bulkJobId: number,
    isDelivery: boolean,
    address: IAddressViewModel
): Promise<void> {
    const endpoint = isDelivery ? 'job/UpdateBulkJobDeliveryAddress' : 'job/UpdateBulkJobPickupAddress';
    return apiClient.post(endpoint, {jobId: bulkJobId, address});
}

// ── Pricing ─────────────────────────────────────────────────────────

export interface JobRatePreview {
    rate: number;
    description: string | null;
}

export function previewJobRate(jobId: number): Promise<JobRatePreview> {
    return apiClient.get<JobRatePreview>('job/RecalculateJobRate', {jobId});
}

export interface JobRateBatchPreview extends JobRatePreview {
    jobId: number;
    jobNo: string | null;
    currentAmount: number;
    isPrebook: boolean;
    /** A hand-set price — never offer to overwrite it. */
    ratedManually: boolean;
    /** This job could not be rated; the rest of the batch is still valid. */
    failed: boolean;
}

/**
 * Previews rates for a whole family in one round-trip. Used after a date cascade so every
 * resulting price change can be shown in a single dialog. Throws 403 when the user lacks the
 * recalculate permission — callers swallow that and simply skip the price step.
 */
export function previewJobRates(jobIds: number[]): Promise<JobRateBatchPreview[]> {
    return apiClient.get<JobRateBatchPreview[]>('job/RecalculateJobRates', {jobIds: jobIds.join(',')});
}

export function applyJobRate(jobId: number, isPrebook: boolean): Promise<void> {
    return apiClient.post('job/ApplyRecalculatedJobRate', null, {
        params: {jobId, isPrebook},
    });
}

export interface SetManualMilesResult {
    rate: number;
    /** The price was set by hand, so it was not recalculated from the new miles. */
    priceLocked: boolean;
}

/** Sets the miles a job is priced on (null reverts to the calculated route) and re-rates it. */
export function setManualMiles(jobId: number, miles: number | null, reason: string): Promise<SetManualMilesResult> {
    return apiClient.post<SetManualMilesResult>('job/SetManualMiles', {jobId, miles, reason});
}

/**
 * Sets a linked stop's billed miles, or the miles its driver pay uses when `forDriverPay`. A null `miles` reverts
 * (billed to the calculated detour, driver pay to the billed miles) and the stop is re-priced.
 */
export function setStopMiles(
    jobId: number, miles: number | null, forDriverPay: boolean, reason: string
): Promise<{parentJobId: number}> {
    return apiClient.post<{parentJobId: number}>('job/SetStopMiles', {jobId, miles, forDriverPay, reason});
}

// ── POD Operations ──────────────────────────────────────────────────

export function updatePodDetails(data: UpdatePodDetailsRequest): Promise<void> {
    return apiClient.post('job/UpdatePODDetails', data);
}

export function updateJobReadStatus(jobId: number, hasBeenRead: boolean): Promise<void> {
    return apiClient.post('job/UpdateJobReadStatus', null, {
        params: {jobId, hasBeenRead},
    });
}

export function sendPod(jobId: number, toEmail: string): Promise<unknown> {
    return apiClient.get('job/SendPOD', {jobId, toEmail});
}

export interface SendPodReportRequest {
    jobId: number;
    recipients: string[];
    subject: string;
    body: string;
}

/**
 * Queues the POD report email. Rejects with an ApiError whose `message` is the server's own
 * text, so callers can show the real reason instead of a generic retry prompt.
 *
 * The request renders the PDF inline (S3 photo fetches plus image conversion), so it is given
 * a longer budget than the client default — the ingress allows 300s.
 */
export function sendPodReport(request: SendPodReportRequest): Promise<void> {
    return apiClient.post('job/SendPodReport', request, {timeout: 180000});
}

// ── Photos ──────────────────────────────────────────────────────────

export function getJobDeliveryPhotos(
    jobId: number,
    year: number,
    month: number,
    options?: RequestOptions
): Promise<Is3PhotoInfo[]> {
    return apiClient.get<Is3PhotoInfo[]>('/Job/GetJobDeliveryPhotosAndSignature', {jobId, year, month}, options);
}

export function getJobPickupPhotos(
    jobId: number,
    year: number,
    month: number,
    options?: RequestOptions
): Promise<Is3PhotoInfo[]> {
    return apiClient.get<Is3PhotoInfo[]>('/Job/GetJobPickupPhotos', {jobId, year, month}, options);
}

// ── Reference Data Lists ────────────────────────────────────────────

export function getInternalStatusList(options?: RequestOptions): Promise<InternalStatus[]> {
    return apiClient.get<InternalStatus[]>('job/InternalStatusList', undefined, options);
}

export function getStatusList(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('job/StatusList', undefined, options);
}

export function getSpeedList(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('job/SpeedList', undefined, options);
}

export function getVehicleSizes(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('courier/GetVehicleSizes', undefined, options);
}

export function getLeaveList(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('job/LeaveList', undefined, options);
}

export function getContactList(clientId: number, options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('job/ContactList', {clientId}, options);
}

export function getActiveStaff(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('task/GetStaff', undefined, options);
}

export function getUndeliverableList(options?: RequestOptions): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>('job/UndeliverableList', undefined, options);
}

// ── Job Dispatch Operations ─────────────────────────────────────────

export function allocateJob(courierId: number, jobIds: number[]): Promise<void> {
    return apiClient.post('job/Allocate', {courierId, jobIds});
}

/** Restores then allocates server-side, after the partner/rate guards — so a refusal leaves the old courier on. */
export function reAllocateJob(courierId: number, jobIds: number[]): Promise<void> {
    return apiClient.post('job/ReAllocate', {courierId, jobIds});
}

export function getCourierById(courierId: number): Promise<{ id: string; name: string }> {
    return apiClient.get('courier/GetCourier', {courierId});
}

// ── File Downloads ──────────────────────────────────────────────────

export async function downloadFile(s3Key: string, fileName: string): Promise<void> {
    assertValidS3Key(s3Key);
    assertValidDownloadFileName(fileName);

    const response = await apiClient.postForBlob('/job/DownloadFile', null, {
        params: {key: s3Key},
    });

    downloadBlob(response, fileName);
}

// ── URL Helpers ─────────────────────────────────────────────────────

export function getPodReportUrl(jobId: number): string {
    return `/job/PodReport?jobId=${jobId}`;
}

export function getPodSpreadsheetUrl(jobId: number): string {
    return `/job/PodSpreadsheet?jobId=${jobId}`;
}

/**
 * The job's printable label PDF. Linehaul and flight jobs come back as their DEL leg's label;
 * a bulk row's `id` is a BulkJobId, so pass `isBulk` for those.
 */
export function getJobLabel(jobId: number, isBulk: boolean): Promise<Blob> {
    return apiClient.getForBlob('/job/Label', {params: {jobId, isBulk}, timeout: 60000});
}

export function getOverlayDocumentUrl(jobId: number, documentType: string): string {
    return `/job/OverlayDocument?jobId=${jobId}&documentType=${encodeURIComponent(documentType)}`;
}

// ── PDF Overlay Documents ───────────────────────────────────────────

/** An overlay document offered in the job export menu (from the Configurator template catalogue). */
export interface OverlayDocument {
    documentType: string;
    displayName: string;
    /** True when a template resolves for this job's client; false renders the menu item disabled. */
    available: boolean;
}

export function getJobOverlayDocuments(jobId: number): Promise<OverlayDocument[]> {
    return apiClient.get<OverlayDocument[]>('/job/OverlayDocuments', {jobId});
}

// ── Autocomplete Search ─────────────────────────────────────────────

export function autocompleteSearch(searchTerm: string, url: string): Promise<ISuggestion[]> {
    return apiClient.get<ISuggestion[]>(url, {searchTerm});
}

// ── File Upload Operations ──────────────────────────────────────────

export function getAttachedFiles(jobId: number): Promise<JobFile[]> {
    return apiClient.get<JobFile[]>('/job/getAttachedFiles', {jobId});
}

export async function uploadJobFile(
    jobId: number,
    file: File,
    onProgress?: (percent: number) => void,
): Promise<void> {
    const formData = new FormData();
    formData.append('jobId', jobId.toString());
    formData.append('file', file);
    formData.append('isPOD', 'false');
    if (file.type) {
        formData.append('contentType', file.type);
    }

    await apiClient.uploadFormData('/job/uploadFile', formData, {onProgress});
}

export async function uploadJobDeliveryPhotoOrSignature(
    jobId: number,
    file: File,
    podDescription?: string,
    onProgress?: (percent: number) => void,
): Promise<void> {
    const formData = new FormData();
    formData.append('jobId', jobId.toString());
    formData.append('file', file);
    formData.append('isPOD', 'true');
    if (file.type) {
        formData.append('contentType', file.type);
    }
    if (podDescription) {
        formData.append('podDescription', podDescription);
    }

    await apiClient.uploadFormData('/job/uploadJobDeliveryPhotoOrSignature', formData, {onProgress});
}

export function deleteJobFile(jobId: number, s3Key: string): Promise<void> {
    return apiClient.delete('/job/DeleteFile', {params: {jobId, key: s3Key}});
}

export function deleteJobDeliveryPhotoOrSignature(jobId: number, s3Key: string): Promise<void> {
    return apiClient.delete('/job/DeleteJobDeliveryPhotoOrSignature', {params: {jobId, key: s3Key}});
}

export function getSpeedColours(options?: RequestOptions): Promise<ISpeedColour[]> {
    return apiClient.get<ISpeedColour[]>('job/SpeedColours', undefined, options);
}
