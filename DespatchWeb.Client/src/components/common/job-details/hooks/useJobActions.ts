/**
 * useJobActions - Extracts all job-specific click/edit handlers from JobDetails.
 *
 * Groups dialog integration, field editing, toggle, and recurring-job handlers
 * into a single hook so the root component stays focused on layout and rendering.
 */

import {useState, useCallback, useRef} from 'react';
import type {Dayjs} from 'dayjs';
import type {IJob, IAddressViewModel, UpdatePodDetailsRequest} from '../JobDetails.types';
import {JOB_TYPE_OPTIONS, TRACKING_OPTIONS, NOTIFY_OPTIONS, ACCEPTED_OPTIONS, podMediaJobId} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import JobRelationshipType from '../../../../types/enums/job-relationship-type.enum';
import {DaysOfWeek, DaysOfWeekHelpers} from '../../../../types/enums/days-of-week.enum';
import {AddressType} from '../../../../types/enums/address-type.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {formatDateForApi, formatLongDate} from '../../../../utils/dateUtils';
import type {DateCascadeFamilyMember} from '../../../../api/jobDetailApi';
import type {CascadeChoice} from '../../../dialogs/cascade-date-confirm-dialog';
import {getPriceBreakdowns} from '../../../../api/pricingBreakdownApi';
import {getSplitPricingBreakdown} from '../../../../api/splitPriceBreakdownApi';
import {
    getSpeedList,
    getVehicleSizes,
    getLeaveList,
    getContactList,
    getStatusList,
    getActiveStaff,
    getUndeliverableList,
    getInternalStatusList,
    autocompleteSearch,
    getPodReportUrl,
    getPodSpreadsheetUrl,
    getOverlayDocumentUrl,
    getJobOverlayDocuments,
    saveRecurringFlight,
    setManualMiles,
} from '../../../../api/jobDetailApi';
import type {OverlayDocument} from '../../../../api/jobDetailApi';
import {
    sendToPartner,
} from '../../../../api/jobListApi';
import type {DispatchConfirmation, DispatchType} from '../../../dialogs/dispatch-dialog';
import type {ISuggestion} from '../../../../types/interfaces/job.interface';
import {toastService} from '../../../../services/toastService';
import {executeDispatchConfirmation} from '../../../dialogs/dispatch-dialog/executeDispatch';
import {errorMessageOf} from '../../../../utils/errorMessage';

interface TextDialogState {
    open: boolean;
    title: string;
    label: string;
    initialValue: string;
    field: string;
    okLabel?: string;
    allowClear?: boolean;
    onSubmitExtra?: () => void;
}

/**
 * Partner-job gate. Maps a JobProperty / field key the user is editing locally
 * to the JobChangeField string used by the inter-tenant change-request
 * workflow, plus a serialiser that converts the dialog's chosen value into
 * the string payload the change-request dialog can pre-populate from.
 *
 * When a partner job is detected, the affected save path forwards the
 * captured value to `onRequestPartnerChange` instead of calling `updateField`
 * (or `updateAddress`), so the change is only ever persisted when the
 * counterparty approves the change request — never speculatively on the
 * caller side. Address and datetime fields need extra context (timezone /
 * structured payload), so they handle their own routing inline rather than
 * going through this map.
 */
const PARTNER_GATE_SIMPLE: Record<string, {
    changeRequestField: string;
    serialise: (value: unknown) => string;
}> = {
    [JobProperty.Amount]: {changeRequestField: 'PartnerAgreedRate', serialise: v => String(v ?? '').trim()},
    [JobProperty.SpeedID]: {changeRequestField: 'Speed', serialise: v => String(v ?? '')},
    [JobProperty.Items]: {changeRequestField: 'Quantity', serialise: v => String(v ?? '')},
    [JobProperty.AcceptedJobTypeID]: {changeRequestField: 'AcceptedJobTypeID', serialise: v => String(v ?? '')},
    [JobProperty.DGClass]: {changeRequestField: 'DGClass', serialise: v => String(v ?? '')},
    [JobProperty.Direct]: {changeRequestField: 'Direct', serialise: v => v ? 'true' : 'false'},
    [JobProperty.FromContactName]: {changeRequestField: 'FromContactName', serialise: v => String(v ?? '')},
    [JobProperty.FromContactPhone]: {changeRequestField: 'FromContactPhone', serialise: v => String(v ?? '')},
    [JobProperty.ToContactName]: {changeRequestField: 'ToContactName', serialise: v => String(v ?? '')},
    [JobProperty.ToContactPhone]: {changeRequestField: 'ToContactPhone', serialise: v => String(v ?? '')},
};

/** Datetime fields gated for partner jobs — handled inline so the timezone from the picker survives. */
const PARTNER_GATED_DATETIME_FIELDS = new Set<string>([
    JobProperty.Date,
    JobProperty.PuTime,
    JobProperty.DeliverBy,
    JobProperty.BookedTime,
]);

/** Serialise an AddressViewModel into the JSON payload the change-request dialog expects. */
function serialisePartnerAddress(addr: IAddressViewModel): string {
    return JSON.stringify({
        addressLine1: addr.addressLine1 ?? '',
        addressLine2: addr.addressLine2 ?? '',
        addressLine3: addr.addressLine3 ?? '',
        addressLine4: addr.addressLine4 ?? '',
        addressLine5: addr.addressLine5 ?? '',
        addressLine6: addr.addressLine6 ?? '',
        addressLine7: addr.addressLine7 ?? '',
        addressLine8: addr.addressLine8 ?? '',
        fullAddress: addr.fullAddress ?? '',
    });
}

const emptyTextDialog: TextDialogState = {
    open: false,
    title: '',
    label: '',
    initialValue: '',
    field: '',
};

/** Date fields that can cascade across a job family (mirrors JobController.IsDateCascadeField). */
const DATE_CASCADE_FIELDS = new Set<string>([JobProperty.Date, JobProperty.BookedTime]);

interface CascadeDialogState {
    open: boolean;
    jobNumber: string;
    newDateLabel: string;
    members: DateCascadeFamilyMember[];
}

const emptyCascadeDialog: CascadeDialogState = {
    open: false,
    jobNumber: '',
    newDateLabel: '',
    members: [],
};

interface UseJobActionsOptions {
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

export function useJobActions({
    job,
    isRecurringJob,
    isUsCustomer,
    isNetworkPartner = false,
    showToast,
    updateField,
    updateAddress,
    updatePod,
    dispatchJob,
    refreshAndNotify,
    invalidateJobLists,
    invalidatePhotos,
    checkForRateChange,
    checkForRateChanges,
    invalidateAllJobDetails,
    relatedJobs,
    onStatusChange,
    onRequestPartnerChange,
    onChangeArchivedCourier,
    onNavigateToJob,
}: UseJobActionsOptions) {

    // Universal dispatch dialog state. JobDetails renders the dialog inline and
    // wires its callbacks back through `dispatchDialogConfirmCourier` /
    // `dispatchDialogConfirmPartner`.
    const [dispatchDialog, setDispatchDialog] = useState<{open: boolean; initialType: DispatchType}>(
        {open: false, initialType: 'Courier'},
    );
    const closeDispatchDialog = useCallback(() => {
        setDispatchDialog((s) => ({...s, open: false}));
    }, []);

    // Saved-flight dialog state (recurring flight bookings only). JobDetails
    // renders the dialog inline and wires `closeSavedFlightDialog` /
    // `savedFlightDialogConfirm` back to the hook.
    const [savedFlightDialog, setSavedFlightDialog] = useState<{
        open: boolean;
        bookingId: number;
        fromAirportId?: number;
        toAirportId?: number;
        currentValue?: string;
        departureDate?: Dayjs;
        showAirportPickers?: boolean;
    }>({open: false, bookingId: 0});
    const closeSavedFlightDialog = useCallback(() => {
        setSavedFlightDialog((s) => ({...s, open: false}));
    }, []);

    // Create-ahead backfill dialog state. Opened by handleInitialDaysChange
    // when the operator raises RecurringInitialDays. JobDetails renders the
    // dialog inline and wires closeCreateAheadBackfillDialog back to us.
    const [createAheadBackfillDialog, setCreateAheadBackfillDialog] = useState<{
        open: boolean;
        jobId: number;
        oldValue: number;
        newValue: number;
    }>({open: false, jobId: 0, oldValue: 0, newValue: 0});
    const closeCreateAheadBackfillDialog = useCallback(() => {
        setCreateAheadBackfillDialog((s) => ({...s, open: false}));
    }, []);

    // Stable ref for job so callbacks don't recreate on every job change.
    // Assigned synchronously (not via useEffect) so it's never one render behind.
    const jobRef = useRef(job);
    jobRef.current = job;

    // ── Partner-job gating ────────────────────────────────────────
    //
    // Every save path that could mutate a manual-approval field on a partner
    // job funnels through `tryRoutePartnerEdit`. When the job is a partner
    // job AND the field has a change-request mapping, we hand the captured
    // value (already collected via the main edit dialog) to the locked
    // confirmation dialog and bail out before reaching `updateField` /
    // `updateAddress`. Nothing is persisted locally — the value only takes
    // effect after the counterparty approves the change request.

    const tryRoutePartnerEdit = useCallback((field: string, value: unknown): boolean => {
        const j = jobRef.current;
        if (!j?.isPartnerJob || !onRequestPartnerChange) return false;
        const gate = PARTNER_GATE_SIMPLE[field];
        if (!gate) return false;
        onRequestPartnerChange(gate.changeRequestField, gate.serialise(value), true);
        return true;
    }, [onRequestPartnerChange]);

    // ── Cascade Date Confirm Dialog ────────────────────────────────

    const [cascadeDialog, setCascadeDialog] = useState<CascadeDialogState>(emptyCascadeDialog);
    // Same promise-resolver pattern as the text dialog below — keeps the flow inline in
    // editDateAndTime rather than routing through a window-level dialog registry.
    const cascadeResolveRef = useRef<((choice: CascadeChoice | null) => void) | null>(null);

    const resolveCascade = useCallback((choice: CascadeChoice | null) => {
        const resolve = cascadeResolveRef.current;
        cascadeResolveRef.current = null;
        setCascadeDialog(emptyCascadeDialog);
        resolve?.(choice);
    }, []);

    const handleCascadeChoose = useCallback((choice: CascadeChoice) => resolveCascade(choice), [resolveCascade]);
    const handleCascadeCancel = useCallback(() => resolveCascade(null), [resolveCascade]);

    // ── Text Dialog ────────────────────────────────────────────────

    const [textDialog, setTextDialog] = useState<TextDialogState>(emptyTextDialog);
    const textDialogRef = useRef(textDialog);
    textDialogRef.current = textDialog;

    // Resolve/reject refs for promise-based text dialog (openTextDialogAsync)
    const textDialogResolveRef = useRef<((value: string | null) => void) | null>(null);

    const openTextDialog = useCallback((
        title: string,
        label: string,
        field: string,
        initialValue: string | number | undefined,
        okLabel?: string,
        onSubmitExtra?: () => void,
        allowClear?: boolean,
    ) => {
        setTextDialog({
            open: true,
            title,
            label,
            initialValue: initialValue?.toString() ?? '',
            field,
            okLabel,
            onSubmitExtra,
            allowClear,
        });
    }, []);

    /** Promise-based wrapper around the text dialog. Resolves with entered value, or null on cancel. */
    const openTextDialogAsync = useCallback((
        title: string,
        label: string,
        field: string,
        initialValue: string,
        okLabel?: string,
    ): Promise<string | null> => {
        return new Promise((resolve) => {
            textDialogResolveRef.current = resolve;
            setTextDialog({
                open: true,
                title,
                label,
                initialValue,
                field,
                okLabel,
            });
        });
    }, []);

    const handleTextDialogSubmit = useCallback(async (value: string) => {
        const j = jobRef.current;
        if (!j) return;
        const dialog = textDialogRef.current;
        const asyncResolve = textDialogResolveRef.current;
        textDialogResolveRef.current = null;
        setTextDialog(emptyTextDialog);

        if (asyncResolve) {
            // Promise-based flow: resolve with value, caller handles save
            asyncResolve(value);
            return;
        }
        // Partner-job manual fields never persist locally — route the
        // captured value to the locked change-request dialog instead.
        if (tryRoutePartnerEdit(dialog.field, value)) return;
        // State-based flow: save field directly (existing behavior)
        await updateField({job: j, field: dialog.field, value, isRecurring: j.preBook});
        dialog.onSubmitExtra?.();
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit]);

    const handleTextDialogCancel = useCallback(() => {
        const asyncResolve = textDialogResolveRef.current;
        textDialogResolveRef.current = null;
        setTextDialog(emptyTextDialog);
        if (asyncResolve) {
            asyncResolve(null);
        }
    }, []);

    // ── Dialog Primitives ──────────────────────────────────────────

    const editDateAndTime = useCallback(async (field: string, title: string, dateTime?: unknown, timezone?: string | {text?: string}, allowClear?: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('EditDateTime')).showEditDateAndTimeDialog({
            title,
            fieldName: field,
            dateTime: dateTime as any,
            defaultTimeZone: timezone,
            readOnly: !!j.locked,
            allowClear,
        });
        if (!result) return;
        // Clear: persist an empty value so the backend nulls the field (works on
        // active and archived jobs alike). No partner-gating — CompletedTime is
        // never a partner-managed field.
        if (result.cleared) {
            if (j.isBulkJob) {
                const {updateBulkJobDetail} = await import('../../../../api/jobDetailApi');
                await updateBulkJobDetail(j.id, result.fieldName, '', result.timezone);
            } else {
                const {updateJobDetail} = await import('../../../../api/jobDetailApi');
                await updateJobDetail(j.id, result.fieldName, '', j.preBook, result.timezone);
            }
            showToast(`${j.jobNo} updated`, 'success');
            await refreshAndNotify();
            return;
        }
        // Partner-job rated datetimes (Date / PuTime / DeliverBy / BookedTime)
        // never persist locally — forward to the locked change-request dialog
        // with the chosen value serialised to an offset-aware ISO string so
        // the counterparty sees the exact moment requested.
        if (j.isPartnerJob && onRequestPartnerChange && PARTNER_GATED_DATETIME_FIELDS.has(result.fieldName)) {
            const serialised = formatDateForApi(result.value as Dayjs, result.timezone);
            onRequestPartnerChange(result.fieldName, serialised, true);
            return;
        }
        if (j.isBulkJob) {
            const {updateBulkJobDetail} = await import('../../../../api/jobDetailApi');
            await updateBulkJobDetail(j.id, result.fieldName, result.value, result.timezone);
            showToast(`${j.jobNo} updated`, 'success');
            await refreshAndNotify();
            return;
        }

        const {updateJobDetail, getFamilyForDateChange} = await import('../../../../api/jobDetailApi');

        // Date edits on a family parent ask before moving the linked jobs. The family comes from
        // the server (not the cached related-jobs list) so what the user approves is exactly what
        // gets written, void/locked/partner legs already accounted for.
        let cascadeToChildren = false;
        if (DATE_CASCADE_FIELDS.has(result.fieldName)) {
            let family: DateCascadeFamilyMember[] = [];
            try {
                family = (await getFamilyForDateChange(j.id)).members;
            } catch {
                // Family lookup is advisory — fall through to a plain single-job edit.
            }

            if (family.some(m => m.cascadable)) {
                const choice = await new Promise<CascadeChoice | null>((resolve) => {
                    cascadeResolveRef.current = resolve;
                    setCascadeDialog({
                        open: true,
                        jobNumber: j.jobNo,
                        newDateLabel: formatLongDate(result.value as Dayjs, isUsCustomer),
                        members: family,
                    });
                });
                if (choice === null) return;
                cascadeToChildren = choice === 'all';
            }
        }

        const response = await updateJobDetail(
            j.id, result.fieldName, result.value, j.preBook, result.timezone, {cascadeToChildren});

        const updatedJobIds = response?.updatedJobIds ?? [j.id];
        const failedCount = response?.failedJobIds?.length ?? 0;
        if (failedCount > 0) {
            showToast(
                `Date updated on ${updatedJobIds.length} of ${updatedJobIds.length + failedCount} jobs`,
                'warning');
        } else if (cascadeToChildren && updatedJobIds.length > 1) {
            showToast(`${j.jobNo} and ${updatedJobIds.length - 1} linked jobs updated`, 'success');
        } else {
            showToast(`${j.jobNo} updated`, 'success');
        }

        await refreshAndNotify();

        // Nothing re-prices itself any more — surface every resulting price change for the user
        // to accept or decline. Silently swallowed when they lack the recalculate permission.
        // Manually-priced jobs are filtered out per-job, so a hand-priced parent must not
        // suppress the probe for its children.
        if (DATE_CASCADE_FIELDS.has(result.fieldName)) {
            await checkForRateChanges(updatedJobIds);
        }
    }, [showToast, refreshAndNotify, onRequestPartnerChange, isUsCustomer,
        checkForRateChanges]);

    const editDate = useCallback(async (field: string, title: string, dateTime?: unknown, timezone?: string | {text?: string}) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('EditDateTime')).showEditDateDialog({
            title,
            fieldName: field,
            dateTime: dateTime as any,
            defaultTimeZone: timezone,
            readOnly: !!j.locked,
        });
        if (!result) return;
        // Partner-job rated dates route through the locked change-request
        // dialog instead of persisting locally.
        if (j.isPartnerJob && onRequestPartnerChange && PARTNER_GATED_DATETIME_FIELDS.has(result.fieldName)) {
            const serialised = formatDateForApi(result.value as Dayjs, result.timezone);
            onRequestPartnerChange(result.fieldName, serialised, true);
            return;
        }
        await updateField({job: j, field: result.fieldName, value: result.value, isRecurring: j.preBook, timezone: result.timezone});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, onRequestPartnerChange]);

    const showSelectDialog = useCallback(async (
        items: Array<{id: number; text: string}>,
        fieldName: string,
        title: string,
        initialValue?: string | number | null,
        showCheckbox?: boolean,
        checkboxLabel?: string,
    ) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('Select')).showSelectDialog({
            title,
            fieldName,
            items,
            initialValue,
            showCheckbox,
            checkboxLabel,
        });
        if (!result) return;

        // FromContactName writes to PickupFromContact, a free-text column on
        // TucJob — we want the contact's display name, not the lookup id the
        // dropdown surfaces by default. Every other select field routes an
        // id-typed FK column, so the default `result.value` is correct.
        const payload = fieldName === JobProperty.FromContactName ? result.text : result.value;

        // Partner-job manual fields (e.g. Speed, DG Class, Job Type) never
        // persist locally. The DG documentation side-effect drops off here —
        // a follow-up change request would need to be filed separately if
        // the counterparty wants both at once.
        if (tryRoutePartnerEdit(fieldName, payload)) return;

        if (fieldName === JobProperty.DGClass && result.checkboxValue !== undefined) {
            await updateField({job: j, field: fieldName, value: payload, isRecurring: j.preBook});
            if (j.dgDocumentation !== result.checkboxValue) {
                await updateField({job: j, field: JobProperty.DGDocumentation, value: result.checkboxValue, isRecurring: j.preBook});
            }
        } else {
            await updateField({job: j, field: fieldName, value: payload, isRecurring: j.preBook});
        }
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit]);

    const showAutocompleteDialog = useCallback(async (
        url: string,
        placeholder: string,
        fieldName: string,
        title: string,
        existingItem?: any,
        showRerateOption?: boolean,
    ) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('AutoComplete')).open(
            title,
            placeholder,
            (searchTerm: string) => autocompleteSearch(searchTerm, url),
            existingItem,
            showRerateOption,
        );
        if (!result) return;
        await updateField({job: j, field: fieldName, value: result.item.id, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // ── Address Handlers ───────────────────────────────────────────

    const handleEditAddress = useCallback(async (isDelivery: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        const existing = isDelivery ? j.deliveryAddress : j.pickupAddress;
        const result = await (await loadDialog('EditAddress')).open(
            existing as any,
            undefined,
            undefined,
            undefined,
            isUsCustomer,
            undefined,
            isDelivery ? AddressType.Delivery : AddressType.Pickup,
            !!j.locked,
        );
        if (!result) return;
        // Partner-job address edits never write locally — forward the captured
        // address (as the JSON shape the change-request dialog expects) to
        // the locked confirmation dialog. Only an approved change request
        // mutates the address on either side.
        if (j.isPartnerJob && onRequestPartnerChange) {
            const changeField = isDelivery ? 'DeliveryAddress' : 'PickupAddress';
            onRequestPartnerChange(changeField, serialisePartnerAddress(result as IAddressViewModel), true);
            return;
        }
        const lookUpMilesAgain = j.distanceIsManual
            && await (await loadDialog('ManualMilesAddress')).open({
                jobNumber: j.jobNo,
                miles: j.distance,
                unit: isUsCustomer ? 'miles' : 'km',
            }) === 'lookup';
        await updateAddress({job: j, address: result as any, isDelivery});
        if (lookUpMilesAgain) {
            try {
                await setManualMiles(j.id, null, 'Address changed, miles looked up again');
                showToast(`${j.jobNo} miles looked up again and re-rated`, 'success');
            } catch (e) {
                showToast(`${j.jobNo} address saved, but the miles could not be looked up again: ${errorMessageOf(e, 'Try again from the miles dialog.')}`, 'error');
            }
        }
        await refreshAndNotify();
    }, [isUsCustomer, updateAddress, refreshAndNotify, onRequestPartnerChange, showToast]);

    const handleEditPickupAddress = useCallback(() => handleEditAddress(false), [handleEditAddress]);
    const handleEditDeliveryAddress = useCallback(() => handleEditAddress(true), [handleEditAddress]);

    const handleEditFromContact = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit from contact name', 'From contact name…', JobProperty.FromContactName, j.fromContactName);
    }, [openTextDialog]);

    const handleEditToContact = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit to contact name', 'To contact name…', JobProperty.ToContactName, j.deliverToContact);
    }, [openTextDialog]);

    const handleEditFromContactPhone = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit from contact phone', 'From contact phone…', JobProperty.FromContactPhone, j.fromContactNumber);
    }, [openTextDialog]);

    const handleEditToContactPhone = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit to contact phone', 'To contact phone…', JobProperty.ToContactPhone, j.toContactPhone);
    }, [openTextDialog]);

    // ── Toggle Handlers ────────────────────────────────────────────

    const handleToggleProperty = useCallback(async (property: string, currentValue: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        const newValue = !currentValue;
        // Partner-job-gated toggles (e.g. Direct) never persist locally — route
        // the desired new state to the locked change-request dialog.
        if (tryRoutePartnerEdit(property, newValue)) return;
        const updates: Promise<unknown>[] = [
            updateField({job: j, field: property, value: newValue, isRecurring: j.preBook}),
        ];
        if (property === JobProperty.Reprice && newValue) {
            updates.push(updateField({job: j, field: JobProperty.InternalStatusID, value: 4, isRecurring: j.preBook}));
        }
        await Promise.all(updates);
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit]);

    const handleVoidClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (!j.void) {
            const result = await (await loadDialog('VoidJobConfirmation')).open({
                id: j.id,
                jobNo: j.jobNo,
                isBulkJob: j.isBulkJob,
                isArchived: j.isArchived,
            });
            if (result) {
                await refreshAndNotify();
                await invalidateJobLists();
            }
        } else {
            await updateField({job: j, field: JobProperty.Void, value: false, isRecurring: j.preBook});
            await refreshAndNotify();
        }
    }, [updateField, refreshAndNotify, invalidateJobLists]);

    const handleActiveClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Active, value: !j.active, isRecurring: true});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    /**
     * Guided "mark as done" flow. Confirms the POD time and POD name, completes the
     * job in a single call, then offers an optional POD photo upload.
     *
     * Both fields are always confirmed rather than reused when already populated: a
     * job materialised from a recurring booking inherits the template's POD name (a
     * whitespace value renders as blank but is truthy), which silently skipped the
     * prompt and left the operator unable to record who actually signed.
     *
     * @param startWith - which field to prompt for first ('time' = default, 'name' = POD Name first)
     */
    const markJobAsDone = useCallback(async (startWith: 'time' | 'name' = 'time') => {
        const j = jobRef.current;
        if (!j) return;

        // Completion is written by job/UpdatePODDetails, which only knows tucJob and
        // tucJobArchive rows. A recurring booking id or a bulk-schedule id would be
        // written nowhere at all, so refuse up front instead of failing invisibly.
        if (j.preBook || isRecurringJob) {
            showToast("Recurring bookings can't be completed here. Open the live job for this run.", 'warning');
            return;
        }
        if (j.isBulkJob) {
            showToast("Scheduled jobs can't be completed here.", 'warning');
            return;
        }

        const collectPodTime = async (): Promise<string | null> => {
            const current = jobRef.current ?? j;
            const result = await (await loadDialog('EditDateTime')).showEditDateAndTimeDialog({
                title: 'POD time',
                fieldName: JobProperty.CompletedTime,
                dateTime: current.completedTime,
                defaultTimeZone: (current.deliveryTimeZone as any)?.text,
            });
            if (!result?.value) {
                showToast('Enter a POD time to close this job.', 'warning');
                return null;
            }
            return formatDateForApi(result.value, (current.deliveryTimeZone as any)?.text);
        };

        const collectPodName = async (): Promise<string | null> => {
            const current = jobRef.current ?? j;
            const name = await openTextDialogAsync(
                'POD name',
                'POD name…',
                JobProperty.PodName,
                current.podName?.trim() ?? '',
                'Complete job',
            );
            if (!name?.trim()) {
                showToast('Enter a POD name to close this job.', 'warning');
                return null;
            }
            return name.trim();
        };

        let podTime: string | null | undefined;
        let podName: string | null | undefined;

        if (startWith === 'name') {
            podName = await collectPodName();
            if (podName === null) return;
            podTime = await collectPodTime();
            if (podTime === null) return;
        } else {
            podTime = await collectPodTime();
            if (podTime === null) return;
            podName = await collectPodName();
            if (podName === null) return;
        }

        // Complete first. UpdatePODDetails persists the POD name, POD time, done flag
        // and status in one call, so the job cannot be left active if the operator
        // walks away from the optional photo dialog below (that dialog blocks Escape
        // and backdrop clicks, so its promise can stay pending indefinitely).
        await updatePod({
            jobId: j.id,
            jobStatus: '6',
            podName: podName,
            podTime: podTime || '',
        });
        showToast(`${j.jobNo} completed`, 'success');
        await refreshAndNotify();

        // POD file upload (optional — user can skip by closing the dialog)
        try {
            await (await loadDialog('JobFileUpload')).open(j.id, 'POD');
        } catch {
            // Upload dialog not available or user cancelled — the job is already completed
        }
        await invalidatePhotos();
    }, [isRecurringJob, openTextDialogAsync, updatePod, refreshAndNotify, invalidatePhotos, showToast]);

    const handleDoneClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        // Uncompleted: toggle done off. Not on an archive — Restore only touches live rows,
        // so there is nothing that could put a half-undone archive right again.
        if (j.done) {
            if (j.isArchived) {
                showToast(`${j.jobNo} is archived and completed, so it can't be marked not done.`, 'warning');
                return;
            }
            await updateField({job: j, field: JobProperty.Delivered, value: false, isRecurring: j.preBook});
            await refreshAndNotify();
            return;
        }
        // Completing: enter guided flow
        await markJobAsDone();
    }, [updateField, refreshAndNotify, markJobAsDone, showToast]);

    const handleTailLiftPuClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (j.tailLiftPu && (!j.parcelDimensions || j.parcelDimensions.length === 0)) {
            showToast('Enter the parcels for this job first.', 'warning');
            return;
        }
        if (j.isBulkJob) {
            showToast("Tail lift pickup isn't available for scheduled jobs.", 'warning');
            return;
        }
        await updateField({job: j, field: JobProperty.TailLiftPu, value: !j.tailLiftPu, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, showToast]);

    const handleTailLiftDoClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (j.tailLiftPu && (!j.parcelDimensions || j.parcelDimensions.length === 0)) {
            showToast('Enter the parcels for this job first.', 'warning');
            return;
        }
        if (j.isBulkJob) {
            showToast("Tail lift drop-off isn't available for scheduled jobs.", 'warning');
            return;
        }
        await updateField({job: j, field: JobProperty.TailLiftDo, value: !j.tailLiftDo, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, showToast]);

    const handlePrivateResChange = useCallback(async (isResidential: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        if (j.isBulkJob) {
            showToast("Deliver to private residential isn't available for scheduled jobs.", 'warning');
            return;
        }
        await updateField({job: j, field: JobProperty.DeliverToPrivateRes, value: isResidential, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, showToast]);

    // ── Field-Specific Handlers ────────────────────────────────────

    const handleCourierClick = useCallback(() => {
        // Archived jobs can't be re-dispatched — the allocate path only touches
        // live rows — so the courier click routes to the change-paid-courier flow.
        const j = jobRef.current;
        if (j?.isArchived && onChangeArchivedCourier) {
            onChangeArchivedCourier({id: j.id, jobNo: j.jobNo});
            return;
        }
        // Opens the universal DispatchDialog. JobDetails owns the render —
        // we just toggle state and supply the confirm callbacks below.
        setDispatchDialog({open: true, initialType: 'Courier'});
    }, [onChangeArchivedCourier]);

    // Confirm: Courier / Agent / NP picked in the dispatch dialog. Routes the
    // write to the right server path:
    //   - Recurring tucJobBooking → updateField on CourierID / AgentId / NpAgentId
    //   - Non-recurring tucJob, type=Courier → dispatchJob (allocateJobs API)
    //   - Non-recurring tucJob, type=Agent → assignAgentToJob (flight gate + email)
    //   - Non-recurring tucJob, type=NP → assignNpAgentToJob (stamps NpAgentId)
    const dispatchDialogConfirmCourier = useCallback(async (
        {type, destination, emailSubject, emailNote, includeStopJobs, awb, resend}: DispatchConfirmation,
    ) => {
        const j = jobRef.current;
        if (!j) return;

        // Live jobs take the dedicated endpoints via the shared executor — neither
        // JobProperty.AgentId nor JobProperty.NpAgentId is accepted for a tucJob, so a
        // field write here is exactly what used to make job-detail assignment fail.
        // Recurring bookings genuinely do support both fields and keep the field write.
        if ((type === 'Agent' || type === 'NP') && !isRecurringJob) {
            try {
                const {message, severity} = await executeDispatchConfirmation(
                    {id: j.id, jobNo: j.jobNo, assignedCourierId: j.assignedCourier?.id},
                    {type, destination, emailSubject, emailNote, includeStopJobs, awb, resend},
                );
                await refreshAndNotify();
                setDispatchDialog((s) => ({...s, open: false}));
                if (severity === 'warning') {
                    toastService.showWarningToast(message);
                } else {
                    toastService.showSuccessToast(message);
                }
            } catch (err) {
                const message = errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again.");
                throw new Error(message, {cause: err});
            }
            return;
        }

        const targetField =
            type === 'Agent' ? JobProperty.AgentId :
            type === 'NP' ? JobProperty.NpAgentId :
            JobProperty.CourierID;

        try {
            if (!isRecurringJob && type === 'Courier') {
                await dispatchJob({job: j, courierId: destination.id});
            } else {
                await updateField({job: j, field: targetField, value: destination.id, isRecurring: j.preBook});
            }
            await refreshAndNotify();
            setDispatchDialog((s) => ({...s, open: false}));
        } catch (err) {
            const message = errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again.");
            throw new Error(message, {cause: err});
        }
    }, [isRecurringJob, dispatchJob, updateField, refreshAndNotify]);

    // Unassign: clear the courier on a recurring job booking. Mirrors the
    // recurring branch of dispatchDialogConfirmCourier but sends an empty value,
    // which the server maps to a NULL CourierId (same clear-by-empty-string idiom
    // as the route field). Only wired for recurring jobs; the dialog gates the
    // affordance so this never runs for a live tucJob.
    const dispatchDialogUnassignCourier = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        try {
            await updateField({job: j, field: JobProperty.CourierID, value: '', isRecurring: j.preBook});
            await refreshAndNotify();
            setDispatchDialog((s) => ({...s, open: false}));
        } catch (err) {
            const message = errorMessageOf(err, 'Unassign failed');
            throw new Error(message, {cause: err});
        }
    }, [updateField, refreshAndNotify]);

    // Confirm: DFRNT Partner picked in the dispatch dialog. Sends the job to the
    // partner with the agreed rate. Recurring + bulk + archived jobs disable
    // this radio at the dialog level — this callback only fires for standard
    // active non-archived tucJobs.
    //
    // The IM round-trip can take several seconds, so we close the dialog
    // synchronously and surface progress via a sticky loading toast that morphs
    // into success/error when the call resolves. The dispatcher is free to
    // continue working in the meantime.
    const dispatchDialogConfirmPartner = useCallback(async (
        partner: ISuggestion,
        agreedRate: number,
    ): Promise<void> => {
        const j = jobRef.current;
        if (!j) return;
        setDispatchDialog((s) => ({...s, open: false}));
        const toast = toastService.showLoadingToast(
            `Sending job ${j.jobNo} to ${partner.text}…`,
        );
        sendToPartner(j.id, partner.id, agreedRate)
            .then(async (result) => {
                if (!result.success) {
                    toast.update(
                        result.message || `Couldn't send job ${j.jobNo} to ${partner.text}. Try again.`,
                        'error',
                    );
                    return;
                }
                toast.update(
                    `Job ${j.jobNo} sent to ${partner.text} — tracking: ${result.trackingNumber}`,
                    'success',
                );
                await refreshAndNotify();
            })
            .catch((err: unknown) => {
                toast.update(errorMessageOf(err, `Couldn't send job ${j.jobNo} to ${partner.text}. Try again.`), 'error');
            });
    }, [refreshAndNotify]);

    const handleEditPodName = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (j.done) {
            openTextDialog('Edit POD name', 'POD name…', JobProperty.PodName, j.podName, undefined, undefined, true);
            return;
        }
        await markJobAsDone('name');
    }, [openTextDialog, markJobAsDone]);

    const handleEditCompletedTime = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (j.done) {
            // Clearing the POD time on an archived completed job is the same un-completion the
            // Done toggle refuses, so the dialog doesn't offer Clear there.
            await editDateAndTime(JobProperty.CompletedTime, 'POD time', j.completedTime, j.deliveryTimeZone, !j.isArchived);
            return;
        }
        await markJobAsDone('time');
    }, [editDateAndTime, markJobAsDone]);

    const handlePricingClick = useCallback(async (hideRecalculate?: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        // A network partner sees their pay, not the tenant's pricing. The server substitutes
        // CourierPayment / CourierFuel for the breakdown rows and returns no split grid, so every
        // NP path — split or not, invoiced or not — is the flat dialog in partner view.
        if (isNetworkPartner) {
            const payLines = await getPriceBreakdowns(j.id, j.preBook, j.isArchived);
            (await loadDialog('PriceBreakdown')).setToastService({showToast});
            await (await loadDialog('PriceBreakdown')).open(
                payLines, j.id, j.preBook, j.isArchived, isUsCustomer, true, undefined, undefined, {partnerView: true},
            );
            return;
        }
        if (j.isInvoiced) {
            showToast(`Job ${j.jobNo} is invoiced, so it can't be modified.`, 'warning');
            return;
        }
        // Partner-side mirrors don't carry the owner's customer breakdown. The only
        // commercially-meaningful field here is PartnerAgreedRate, which is set when
        // the job is dispatched and can only change through a Manual change request.
        // Capture the new rate via the regular edit dialog first, then open the
        // change-request dialog with the field + value locked so the user only
        // adds a reason for the counterparty.
        if (j.isPartnerJob) {
            // A locked partner job is view-only; the partner mirror carries no
            // local breakdown to display, so surface the state rather than
            // opening the editable agreed-rate flow.
            if (j.locked) {
                showToast(`${j.jobNo} is locked — pricing is read-only.`, 'info');
                return;
            }
            if (!onRequestPartnerChange) {
                showToast(`${j.jobNo} is managed by a partner. Use Request Change to negotiate the agreed rate.`, 'info');
                return;
            }
            const newRate = await openTextDialogAsync(
                'New agreed rate',
                'Agreed rate…',
                'PartnerAgreedRate',
                '',
                'Continue',
            );
            if (newRate === null || newRate.trim() === '') return;
            onRequestPartnerChange('PartnerAgreedRate', newRate.trim(), true);
            return;
        }
        // Every split job — parent or child — shares one price breakdown view: the per-leg grid,
        // fetched from the parent and editable from any of them. Saves always land on the parent,
        // which re-derives each leg, so the legs keep summing to the parent. A child opens it with
        // its own leg highlighted.
        const isSplitParent = j.jobRelationshipTypeId === JobRelationshipType.SplitParent;
        const isSplitChild = j.jobRelationshipTypeId === JobRelationshipType.SplitChild;
        if (isSplitParent || isSplitChild) {
            const parentJob = isSplitChild && j.rootParentId != null
                ? relatedJobs.find(rj => rj.id === j.rootParentId)
                : undefined;
            const splitParentId = isSplitChild ? parentJob?.id : j.id;
            const splitParentIsArchived = isSplitChild
                ? (parentJob?.isArchived ?? j.isArchived ?? false)
                : (j.isArchived ?? false);
            const splitBreakdown = splitParentId != null
                ? await getSplitPricingBreakdown(splitParentId, splitParentIsArchived)
                : undefined;
            if (splitBreakdown) {
                (await loadDialog('SplitPricingBreakdown')).setToastService({showToast});
                await (await loadDialog('SplitPricingBreakdown')).open(splitBreakdown, {
                    readOnly: !!j.locked || !!parentJob?.locked,
                    highlightLegId: isSplitChild ? j.id : undefined,
                });
                await refreshAndNotify();
                return;
            }
        }

        const breakdowns = await getPriceBreakdowns(j.id, j.preBook, j.isArchived);
        const isUsingOldAmountMethod = !isUsCustomer && breakdowns.length === 0;
        if (isUsingOldAmountMethod) {
            (await loadDialog('SimplePriceEdit')).setToastService({showToast});
            await (await loadDialog('SimplePriceEdit')).open({
                jobId: j.id,
                jobNumber: j.jobNo,
                currentCharge: j.charge,
                isPrebook: j.preBook,
                isBulk: j.isBulkJob,
                hideRecalculate: hideRecalculate === true,
                readOnly: !!j.locked,
            });
        } else {
            // Reached only when the split-breakdown lookup above found nothing to show (e.g. no
            // pricing items or no live legs at all) — an unusual fallback, not the normal split path.
            const parentJob = isSplitChild && j.rootParentId != null
                ? relatedJobs.find(rj => rj.id === j.rootParentId)
                : undefined;
            const managedElsewhere = parentJob
                ? {parentJobNumber: parentJob.jobNo, onNavigateToParent: () => onNavigateToJob?.(parentJob.id)}
                : undefined;
            (await loadDialog('PriceBreakdown')).setToastService({showToast});
            await (await loadDialog('PriceBreakdown')).open(
                breakdowns, j.id, j.preBook, j.isArchived, isUsCustomer,
                isSplitChild ? true : !!j.locked,
                managedElsewhere,
            );
        }
        await refreshAndNotify();
    }, [isUsCustomer, isNetworkPartner, showToast, refreshAndNotify, onRequestPartnerChange, openTextDialogAsync, relatedJobs, onNavigateToJob]);

    const handleEditMilesClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j || isNetworkPartner) return;
        if (j.isInvoiced) {
            showToast(`Job ${j.jobNo} is invoiced, so it can't be modified.`, 'warning');
            return;
        }
        const dialog = await loadDialog('EditMiles');
        dialog.setToastService({showToast});
        const result = await dialog.open({
            jobId: j.id,
            jobNumber: j.jobNo,
            miles: j.distance,
            isManual: !!j.distanceIsManual,
            readOnly: !!j.locked,
            unit: isUsCustomer ? 'miles' : 'km',
        });
        if (!result) return;
        const distanceLabel = isUsCustomer ? 'Miles' : 'Distance';
        showToast(
            result.priceLocked
                ? `${distanceLabel} saved on ${j.jobNo}. The price was set by hand, so it wasn't recalculated.`
                : `${distanceLabel} saved and ${j.jobNo} re-rated`,
            result.priceLocked ? 'info' : 'success',
        );
        await refreshAndNotify();
    }, [isNetworkPartner, showToast, refreshAndNotify, isUsCustomer]);

    const handleStatusClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const statusList = await getStatusList();
        const result = await (await loadDialog('Select')).showSelectDialog({
            title: 'Status',
            fieldName: JobProperty.Status,
            items: statusList,
            initialValue: j.statusName,
        });
        if (!result) return;
        await updateField({job: j, field: JobProperty.Status, value: result.value, isRecurring: j.preBook});
        await refreshAndNotify();
        onStatusChange?.(result.value as number);
    }, [updateField, refreshAndNotify, onStatusChange]);

    const handleSpeedClick = useCallback(async () => {
        const speeds = await getSpeedList();
        await showSelectDialog(speeds, JobProperty.SpeedID, 'Speed', jobRef.current?.speedName);
    }, [showSelectDialog]);

    const handleSizeClick = useCallback(async () => {
        const sizes = await getVehicleSizes();
        await showSelectDialog(sizes, JobProperty.Size, 'Size', jobRef.current?.size?.text ?? null);
    }, [showSelectDialog]);

    const handleJobTypeClick = useCallback(() => {
        return showSelectDialog(JOB_TYPE_OPTIONS, JobProperty.AcceptedJobTypeID, 'Job type', jobRef.current?.jobTypeDescription);
    }, [showSelectDialog]);

    const handleDgClassClick = useCallback(() => {
        const opts = Array.from({length: 9}, (_, i) => ({id: i + 1, text: String(i + 1)}));
        return showSelectDialog(opts, JobProperty.DGClass, 'DG class', jobRef.current?.dgClass ?? null, true, 'Has Documentation?');
    }, [showSelectDialog]);

    const handleLeaveClick = useCallback(async () => {
        const list = await getLeaveList();
        await showSelectDialog(list, JobProperty.DeliverToLeaveID, 'Leave parcel', jobRef.current?.sigNotRequired || 'Signature Required');
    }, [showSelectDialog]);

    const handleTrackingMethodClick = useCallback(() => {
        const j = jobRef.current;
        return showSelectDialog(TRACKING_OPTIONS, JobProperty.TrackingMethod, 'Tracking method', j?.trackingMethod ? TRACKING_OPTIONS.find(t => t.id === j.trackingMethod)?.text : undefined);
    }, [showSelectDialog]);

    const handleContactClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j?.clientId) return;
        const contacts = await getContactList(j.clientId);
        await showSelectDialog(contacts, JobProperty.FromContactName, 'From contact name', j.fromContactName);
    }, [showSelectDialog]);

    const handleClientClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showAutocompleteDialog('/home/ActiveClients', 'Start typing to enter new client…', JobProperty.ClientID, 'Client', {id: j.clientId, text: j.clientName}, true);
    }, [showAutocompleteDialog]);

    const handleInActiveByClick = useCallback(async () => {
        const staff = await getActiveStaff();
        await showSelectDialog(staff, JobProperty.InActiveDate, 'Inactive by', jobRef.current?.inActiveBy?.text ?? '');
    }, [showSelectDialog]);

    const handleEditDimensions = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        (await loadDialog('EditParcelDimensions')).setToastService({showToast});
        // Partner jobs route through the change-request dialog: the dimensions
        // dialog captures the parcels (no API call, no success toast) and we
        // forward them to the locked confirmation dialog so the user adds a
        // reason and the partner can approve. Bulk jobs never have a partner
        // pairing, so they keep the direct save path.
        // On the Recurring Jobs page j.id is a booking id, numbered independently of live jobs.
        const isBooking = Boolean(j.preBook || isRecurringJob);
        const partnerMode = Boolean(j.isPartnerJob && !j.isBulkJob && !isBooking && onRequestPartnerChange);
        const target = isBooking
            ? {kind: 'booking' as const, bookingId: j.id}
            : j.isBulkJob
                ? {kind: 'bulk' as const, bulkJobId: j.id}
                : {kind: 'job' as const, jobId: j.id};
        const result = await (await loadDialog('EditParcelDimensions')).showEditParcelDimensionsDialog({
            target,
            jobNumber: j.jobNo,
            parcels: j.parcelDimensions || [],
            isUsCustomer: isUsCustomer,
            jobWeight: j.weight,
            calculateDimsOncePerJob: j.calculateDimsOncePerJob,
            partnerMode,
            readOnly: !!j.locked,
        });
        if (!result) return;
        if (partnerMode && onRequestPartnerChange) {
            const payload = JSON.stringify({
                parcels: result.parcels,
                weight: result.totalWeight > 0 ? result.totalWeight : undefined,
                calculateDimsOncePerJob: result.calculateDimsOncePerJob,
            });
            onRequestPartnerChange('Packages', payload, true);
            return;
        }
        await Promise.all([refreshAndNotify(), invalidateAllJobDetails()]);
        if (target.kind === 'job') {
            const jobForRate = j.rootParentId
                ? (relatedJobs.find(rj => rj.id === j.rootParentId) ?? j)
                : j;
            if (!jobForRate.ratedManually) {
                await checkForRateChange(jobForRate);
            }
        }
    }, [isUsCustomer, isRecurringJob, showToast, refreshAndNotify, checkForRateChange, invalidateAllJobDetails, relatedJobs, onRequestPartnerChange]);

    const handleEditRefA = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit RefA', 'RefA…', JobProperty.RefA, j.refA);
    }, [openTextDialog]);

    const handleEditRefB = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit RefB', 'RefB…', JobProperty.RefB, j.refB);
    }, [openTextDialog]);

    const handleEditOurRef = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit our reference', 'Our reference…', JobProperty.OurRef, j.ourRef);
    }, [openTextDialog]);

    const handleEditConNote = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit AWB', 'AWB…', JobProperty.ConNote, j.conNote);
    }, [openTextDialog]);

    const handleEditWeight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit weight', 'Job weight…', JobProperty.Weight, j.weight);
    }, [openTextDialog]);

    const handleEditTrackingMobile = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit tracking mobile', 'Tracking mobile…', JobProperty.TrackingMobile, j.trackingMobile);
    }, [openTextDialog]);

    const handleEditTrackingEmail = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit tracking email', 'Tracking email…', JobProperty.TrackingEmail, j.trackingEmail);
    }, [openTextDialog]);

    const handleEditCustomJobName = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit job name', 'Job name…', JobProperty.CustomJobName, j.customJobName);
    }, [openTextDialog]);

    // ── POD Handlers ───────────────────────────────────────────────

    const handlePodUpload = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        void loadDialog('JobFileUpload').then(d => d.open(podMediaJobId(j), 'POD', j.completedTime));
    }, []);

    const handlePodReport = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getPodReportUrl(podMediaJobId(j)), '_blank');
    }, []);

    const handlePodSpreadsheet = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getPodSpreadsheetUrl(podMediaJobId(j)), '_blank');
    }, []);

    // Extra overlay documents (invoices, manifests, etc.) offered in the export menu. Fetched lazily the
    // first time the menu opens for a job — avoids an HTTP call on every job-detail open.
    const [overlayDocuments, setOverlayDocuments] = useState<OverlayDocument[]>([]);
    const [overlayDocumentsLoading, setOverlayDocumentsLoading] = useState(false);
    const overlayFetchedForJob = useRef<number | null>(null);

    const fetchOverlayDocuments = useCallback(async () => {
        const j = jobRef.current;
        if (!j || overlayFetchedForJob.current === j.id) return;
        overlayFetchedForJob.current = j.id;
        setOverlayDocumentsLoading(true);
        try {
            setOverlayDocuments(await getJobOverlayDocuments(podMediaJobId(j)));
        } catch {
            setOverlayDocuments([]);
        } finally {
            setOverlayDocumentsLoading(false);
        }
    }, []);

    const handleDownloadOverlay = useCallback((documentType: string) => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getOverlayDocumentUrl(podMediaJobId(j), documentType), '_blank');
    }, []);

    const handleSendPodEmail = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('SendPod')).open({
            jobId: podMediaJobId(j),
            jobNo: j.jobNo,
            clientName: j.clientName,
            driverName: j.courierData?.courierName || '',
            deliveryAddress: j.deliveryAddress?.fullAddress || '',
            deliveryDateTime: j._completedTimeLongStr || '',
            bookingContactEmail: j.bookingContactEmail || undefined,
            trackingEmail: j.trackingEmail || undefined,
        });
        if (result) {
            showToast('POD report queued for sending', 'success');
        }
    }, [showToast]);

    // ── Recurring Job Handlers ─────────────────────────────────────

    const handleDaysOfWeekChange = useCallback(async (days: DaysOfWeek[]) => {
        const j = jobRef.current;
        if (!j) return;
        const daysValue = DaysOfWeekHelpers.arrayToBitwise(days);
        await updateField({job: j, field: JobProperty.DaysOfWeek, value: daysValue, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    const handleFrequencyChange = useCallback(async (frequency: number) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Frequency, value: frequency, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // Recurring Route assignment. null clears the assignment (operator
    // picks "None" in the dropdown). Empty string lands on the C#
    // RecurringJobRepository's null-check branch which sets RouteId to
    // NULL via ExecuteUpdate, cascading through the booking tree.
    const handleRouteChange = useCallback(async (routeId: number | null) => {
        const j = jobRef.current;
        if (!j) return;
        const value = routeId === null || routeId === undefined ? '' : String(routeId);
        await updateField({job: j, field: JobProperty.RouteId, value, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // Route master flag on the recurring booking (route pay job: never sent to the phone, hidden from live lists).
    const handleRouteMasterChange = useCallback(async (isMaster: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.IsRouteMaster, value: isMaster, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    const handleHolidayOptionChange = useCallback(async (option: number) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.HolidayDelivery, value: option, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // Persist a new RecurringInitialDays value on the parent recurring
    // template. When the value goes up, open the CreateAheadBackfillDialog
    // to plug the interim gap (dates from today + oldN + 1 through today +
    // newN that would have been materialised had the higher offset been in
    // force yesterday). When it goes down / stays, no dialog — we never
    // delete future jobs (per the README non-goal).
    const handleInitialDaysChange = useCallback(async (initialDays: number) => {
        const j = jobRef.current;
        if (!j) return;
        const oldValue = j.recurringInitialDays ?? 0;
        if (initialDays === oldValue) return;

        await updateField({
            job: j,
            field: JobProperty.RecurringInitialDays,
            value: initialDays,
            isRecurring: j.preBook,
        });
        await refreshAndNotify();

        if (initialDays > oldValue) {
            setCreateAheadBackfillDialog({
                open: true,
                jobId: j.id,
                oldValue,
                newValue: initialDays,
            });
        }
    }, [updateField, refreshAndNotify]);

    const handleEditFirstDue = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.FirstDue, 'First due', j.firstDue);
    }, [editDate]);

    const handleEditStopDate = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.StopDate, 'Stop date', j.stopDate);
    }, [editDate]);

    const handleEditRestartDate = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.RestartDate, 'Restart date', j.restartDate);
    }, [editDate]);

    // ── Saved Flight (recurring flight bookings) ───────────────────

    const handleEditSavedFlight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        setSavedFlightDialog({
            open: true,
            bookingId: j.id,
            fromAirportId: j.fromAirportId,
            toAirportId: j.toAirportId,
            currentValue: j.savedFlightNumber,
            departureDate: j.nextDue ?? j.firstDue,
        });
    }, []);

    // Opens the add-flight dialog for a recurring booking with no route yet.
    // The dialog collects From/To airports + flight number; on confirm we
    // persist all three so push-to-live auto-assign can match.
    const handleAddFlight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        setSavedFlightDialog({
            open: true,
            bookingId: j.id,
            fromAirportId: j.fromAirportId,
            toAirportId: j.toAirportId,
            currentValue: j.savedFlightNumber,
            departureDate: j.nextDue ?? j.firstDue,
            showAirportPickers: true,
        });
    }, []);

    const savedFlightDialogConfirm = useCallback(async (
        flightNumber: string,
        airports?: {fromAirportId: number; toAirportId: number},
    ) => {
        const j = jobRef.current;
        setSavedFlightDialog((s) => ({...s, open: false}));
        if (!j) return;
        if (airports) {
            // Route + flight saved together via the dedicated atomic endpoint.
            await saveRecurringFlight(j.id, airports.fromAirportId, airports.toAirportId, flightNumber);
        } else {
            await updateField({job: j, field: JobProperty.SavedFlightNumber, value: flightNumber, isRecurring: true});
        }
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // ── Missing Field Edit Handlers ────────────────────────────────

    const handleEditAmount = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit amount', 'Amount…', JobProperty.Amount, j.charge);
    }, [openTextDialog]);

    const handleEditItems = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit items', 'Items…', JobProperty.Items, j.items);
    }, [openTextDialog]);

    const handleEditClientCode = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit client code', 'Client code…', JobProperty.ClientCode, (j as any).clientCode);
    }, [openTextDialog]);

    // ── Lock/Unlock ────────────────────────────────────────────────

    const handleLockToggle = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Locked, value: !j.locked, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify]);

    // ── Notify / Accepted ──────────────────────────────────────────

    const handleNotifyClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showSelectDialog(NOTIFY_OPTIONS, JobProperty.NotifiedType, 'Notified', j.notifiedName);
    }, [showSelectDialog]);

    const handleAcceptedClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showSelectDialog(ACCEPTED_OPTIONS, JobProperty.AcceptedType, 'Accepted', j.acceptedName);
    }, [showSelectDialog]);

    // ── Undeliverable ──────────────────────────────────────────────

    const handleUndeliverableClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const list = await getUndeliverableList();
        await showSelectDialog(list, JobProperty.UndeliverableLocationID, 'Undeliverable location', null);
    }, [showSelectDialog]);

    // ── Internal Status ────────────────────────────────────────────

    const handleInternalStatusClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const list = await getInternalStatusList();
        const items = list.map(s => ({id: s.id, text: s.text}));
        await showSelectDialog(items, JobProperty.InternalStatusID, 'Internal status', j.internalStatusId ?? null);
    }, [showSelectDialog]);

    // ── Push to Live (Bulk Jobs) ───────────────────────────────────

    const handlePushToLive = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const {releaseBulkJob} = await import('../../../../api/jobListApi');
        try {
            const {jobNumbers} = await releaseBulkJob(j.id);
            const joined = jobNumbers.join(', ');

            let copied = false;
            try {
                await navigator.clipboard.writeText(joined);
                copied = true;
            } catch {
                // clipboard.writeText rejects in insecure contexts or when the
                // document loses focus; release succeeded, so just skip the copy.
            }

            const copySuffix = copied ? ' (copied to clipboard)' : '';
            showToast(`Bulk job ${j.jobNo} sent to live — ${joined}${copySuffix}`, 'success');
            await refreshAndNotify();
        } catch (err) {
            const message = (err as {message?: string})?.message ?? "Couldn't send the bulk job to live. Try again.";
            showToast(message, 'error');
        }
    }, [showToast, refreshAndNotify]);


    return {
        // Text dialog state
        textDialog,
        handleTextDialogSubmit,
        handleTextDialogCancel,
        cascadeDialog,
        handleCascadeChoose,
        handleCascadeCancel,

        // Dialog primitives (exposed for MetricsGrid)
        editDateAndTime,

        // Address
        handleEditPickupAddress,
        handleEditDeliveryAddress,
        handleEditFromContact,
        handleEditToContact,
        handleEditFromContactPhone,
        handleEditToContactPhone,

        // Toggles
        handleToggleProperty,
        handleVoidClick,
        handleActiveClick,
        handleDoneClick,
        handleTailLiftPuClick,
        handleTailLiftDoClick,
        handlePrivateResChange,

        // Field-specific
        handleCourierClick,
        handleEditPodName,
        handleEditCompletedTime,
        handlePricingClick,
        handleStatusClick,
        handleEditMilesClick,
        handleSpeedClick,
        handleSizeClick,
        handleJobTypeClick,
        handleDgClassClick,
        handleLeaveClick,
        handleTrackingMethodClick,
        handleContactClick,
        handleClientClick,
        handleInActiveByClick,
        handleEditDimensions,
        handleEditRefA,
        handleEditRefB,
        handleEditOurRef,
        handleEditConNote,
        handleEditWeight,
        handleEditTrackingMobile,
        handleEditTrackingEmail,
        handleEditCustomJobName,

        // POD
        handlePodUpload,
        handlePodReport,
        handlePodSpreadsheet,
        handleSendPodEmail,

        // Overlay export documents
        overlayDocuments,
        overlayDocumentsLoading,
        fetchOverlayDocuments,
        handleDownloadOverlay,

        // Recurring
        handleDaysOfWeekChange,
        handleFrequencyChange,
        handleRouteChange,
        handleRouteMasterChange,
        handleHolidayOptionChange,
        handleEditFirstDue,
        handleEditStopDate,
        handleEditRestartDate,
        handleEditSavedFlight,
        handleAddFlight,
        handleInitialDaysChange,

        // Saved-flight dialog — JobDetails renders the dialog and wires these back.
        savedFlightDialog,
        closeSavedFlightDialog,
        savedFlightDialogConfirm,

        // Create-ahead backfill dialog — JobDetails renders it inline.
        createAheadBackfillDialog,
        closeCreateAheadBackfillDialog,

        // Missing field editors
        handleEditAmount,
        handleEditItems,
        handleEditClientCode,

        // Lock/Unlock
        handleLockToggle,

        // Notify / Accepted
        handleNotifyClick,
        handleAcceptedClick,

        // Undeliverable
        handleUndeliverableClick,

        // Internal Status
        handleInternalStatusClick,

        // Push to Live
        handlePushToLive,

        // Universal dispatch dialog — JobDetails renders the dialog and wires
        // these callbacks back to the hook so this hook still owns dispatch logic.
        dispatchDialog,
        closeDispatchDialog,
        dispatchDialogConfirmCourier,
        dispatchDialogUnassignCourier,
        dispatchDialogConfirmPartner,
    };
}
