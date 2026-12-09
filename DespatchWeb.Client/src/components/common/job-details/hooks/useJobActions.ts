import {useCallback, useRef} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import {PARTNER_GATE_SIMPLE} from './jobActionsHelpers';
import {useTextDialog} from './useTextDialog';
import {useDateEditors} from './useDateEditors';
import {usePickerDialogs} from './usePickerDialogs';
import {useAddressActions} from './useAddressActions';
import {useJobToggles} from './useJobToggles';
import {useDispatchActions} from './useDispatchActions';
import {usePricingActions} from './usePricingActions';
import {useFieldEditors} from './useFieldEditors';
import {usePodActions} from './usePodActions';
import {useRecurringActions} from './useRecurringActions';
import {useFlightActions} from './useFlightActions';
import {useJobStatusActions} from './useJobStatusActions';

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
    }, [onRequestPartnerChange, jobRef]);

    const {textDialog, openTextDialog, openTextDialogAsync, handleTextDialogSubmit, handleTextDialogCancel} = useTextDialog({jobRef, refreshAndNotify, tryRoutePartnerEdit, updateField});

    const {cascadeDialog, handleCascadeChoose, handleCascadeCancel, editDateAndTime, editDate} = useDateEditors({checkForRateChanges, isUsCustomer, jobRef, onRequestPartnerChange, refreshAndNotify, showToast, updateField});

    const {showSelectDialog, showAutocompleteDialog} = usePickerDialogs({jobRef, refreshAndNotify, tryRoutePartnerEdit, updateField});

    const {handleEditPickupAddress, handleEditDeliveryAddress, handleEditFromContact, handleEditToContact, handleEditFromContactPhone, handleEditToContactPhone} = useAddressActions({isUsCustomer, jobRef, onRequestPartnerChange, openTextDialog, refreshAndNotify, showToast, updateAddress});

    const {handleToggleProperty, handleVoidClick, handleActiveClick, markJobAsDone, handleDoneClick, handleTailLiftPuClick, handleTailLiftDoClick, handlePrivateResChange} = useJobToggles({invalidateJobLists, invalidatePhotos, isRecurringJob, jobRef, openTextDialogAsync, refreshAndNotify, showToast, tryRoutePartnerEdit, updateField, updatePod});

    const {dispatchDialog, closeDispatchDialog, handleCourierClick, dispatchDialogConfirmCourier, dispatchDialogUnassignCourier, dispatchDialogConfirmPartner} = useDispatchActions({dispatchJob, isRecurringJob, jobRef, onChangeArchivedCourier, refreshAndNotify, updateField});

    const {handlePricingClick, handleEditMilesClick, handleEditDimensions} = usePricingActions({checkForRateChange, invalidateAllJobDetails, isNetworkPartner, isRecurringJob, isUsCustomer, jobRef, onNavigateToJob, onRequestPartnerChange, openTextDialogAsync, refreshAndNotify, relatedJobs, showToast});

    const {handleEditPodName, handleEditCompletedTime, handleStatusClick, handleSpeedClick, handleSizeClick, handleJobTypeClick, handleDgClassClick, handleLeaveClick, handleTrackingMethodClick, handleContactClick, handleClientClick, handleInActiveByClick, handleEditRefA, handleEditRefB, handleEditOurRef, handleEditConNote, handleEditWeight, handleEditTrackingMobile, handleEditTrackingEmail, handleEditCustomJobName, handleEditAmount, handleEditItems, handleEditClientCode} = useFieldEditors({editDateAndTime, jobRef, markJobAsDone, onStatusChange, openTextDialog, refreshAndNotify, showAutocompleteDialog, showSelectDialog, updateField});

    const {handlePodUpload, handlePodReport, handlePodSpreadsheet, overlayDocuments, overlayDocumentsLoading, fetchOverlayDocuments, handleDownloadOverlay, handleSendPodEmail} = usePodActions({jobRef, showToast});

    const {createAheadBackfillDialog, closeCreateAheadBackfillDialog, handleDaysOfWeekChange, handleFrequencyChange, handleRouteChange, handleRouteMasterChange, handleHolidayOptionChange, handleInitialDaysChange, handleEditFirstDue, handleEditStopDate, handleEditRestartDate} = useRecurringActions({editDate, jobRef, refreshAndNotify, updateField});

    const {savedFlightDialog, closeSavedFlightDialog, handleEditSavedFlight, handleAddFlight, savedFlightDialogConfirm} = useFlightActions({jobRef, refreshAndNotify, updateField});

    const {handleLockToggle, handleNotifyClick, handleAcceptedClick, handleUndeliverableClick, handleInternalStatusClick, handlePushToLive} = useJobStatusActions({jobRef, refreshAndNotify, showSelectDialog, showToast, updateField});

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
