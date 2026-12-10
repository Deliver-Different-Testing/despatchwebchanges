import {useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {JOB_TYPE_OPTIONS, TRACKING_OPTIONS} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {getSpeedList, getVehicleSizes, getLeaveList, getContactList, getStatusList, getActiveStaff} from '../../../../api/jobDetailApi';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {useDateEditors} from './useDateEditors';
import type {useJobToggles} from './useJobToggles';
import type {usePickerDialogs} from './usePickerDialogs';
import type {useTextDialog} from './useTextDialog';

interface UseFieldEditorsParams {
    editDateAndTime: ReturnType<typeof useDateEditors>['editDateAndTime'];
    jobRef: RefObject<IJob | undefined>;
    markJobAsDone: ReturnType<typeof useJobToggles>['markJobAsDone'];
    onStatusChange: UseJobActionsOptions['onStatusChange'];
    openTextDialog: ReturnType<typeof useTextDialog>['openTextDialog'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    showAutocompleteDialog: ReturnType<typeof usePickerDialogs>['showAutocompleteDialog'];
    showSelectDialog: ReturnType<typeof usePickerDialogs>['showSelectDialog'];
    updateField: UseJobActionsOptions['updateField'];
}

export function useFieldEditors({editDateAndTime, jobRef, markJobAsDone, onStatusChange, openTextDialog, refreshAndNotify, showAutocompleteDialog, showSelectDialog, updateField}: UseFieldEditorsParams) {
    const handleEditPodName = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        if (j.done) {
            openTextDialog('Edit POD name', 'POD name…', JobProperty.PodName, j.podName, undefined, undefined, true);
            return;
        }
        await markJobAsDone('name');
    }, [openTextDialog, markJobAsDone, jobRef]);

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
    }, [editDateAndTime, markJobAsDone, jobRef]);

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
    }, [updateField, refreshAndNotify, onStatusChange, jobRef]);

    const handleSpeedClick = useCallback(async () => {
        const speeds = await getSpeedList();
        await showSelectDialog(speeds, JobProperty.SpeedID, 'Speed', jobRef.current?.speedName);
    }, [showSelectDialog, jobRef]);

    const handleSizeClick = useCallback(async () => {
        const sizes = await getVehicleSizes();
        await showSelectDialog(sizes, JobProperty.Size, 'Size', jobRef.current?.size?.text ?? null);
    }, [showSelectDialog, jobRef]);

    const handleJobTypeClick = useCallback(() => {
        return showSelectDialog(JOB_TYPE_OPTIONS, JobProperty.AcceptedJobTypeID, 'Job type', jobRef.current?.jobTypeDescription);
    }, [showSelectDialog, jobRef]);

    const handleDgClassClick = useCallback(() => {
        const opts = Array.from({length: 9}, (_, i) => ({id: i + 1, text: String(i + 1)}));
        return showSelectDialog(opts, JobProperty.DGClass, 'DG class', jobRef.current?.dgClass ?? null, true, 'Has Documentation?');
    }, [showSelectDialog, jobRef]);

    const handleLeaveClick = useCallback(async () => {
        const list = await getLeaveList();
        await showSelectDialog(list, JobProperty.DeliverToLeaveID, 'Leave parcel', jobRef.current?.sigNotRequired || 'Signature Required');
    }, [showSelectDialog, jobRef]);

    const handleTrackingMethodClick = useCallback(() => {
        const j = jobRef.current;
        return showSelectDialog(TRACKING_OPTIONS, JobProperty.TrackingMethod, 'Tracking method', j?.trackingMethod ? TRACKING_OPTIONS.find(t => t.id === j.trackingMethod)?.text : undefined);
    }, [showSelectDialog, jobRef]);

    const handleContactClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j?.clientId) return;
        const contacts = await getContactList(j.clientId);
        await showSelectDialog(contacts, JobProperty.FromContactName, 'From contact name', j.fromContactName);
    }, [showSelectDialog, jobRef]);

    const handleClientClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showAutocompleteDialog('/home/ActiveClients', 'Start typing to enter new client…', JobProperty.ClientID, 'Client', j.clientId === undefined ? undefined : {id: j.clientId, text: j.clientName}, true);
    }, [showAutocompleteDialog, jobRef]);

    const handleInActiveByClick = useCallback(async () => {
        const staff = await getActiveStaff();
        await showSelectDialog(staff, JobProperty.InActiveDate, 'Inactive by', jobRef.current?.inActiveBy?.text ?? '');
    }, [showSelectDialog, jobRef]);

    const handleEditRefA = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit RefA', 'RefA…', JobProperty.RefA, j.refA);
    }, [openTextDialog, jobRef]);

    const handleEditRefB = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit RefB', 'RefB…', JobProperty.RefB, j.refB);
    }, [openTextDialog, jobRef]);

    const handleEditOurRef = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit our reference', 'Our reference…', JobProperty.OurRef, j.ourRef);
    }, [openTextDialog, jobRef]);

    const handleEditConNote = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit AWB', 'AWB…', JobProperty.ConNote, j.conNote);
    }, [openTextDialog, jobRef]);

    const handleEditWeight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit weight', 'Job weight…', JobProperty.Weight, j.weight);
    }, [openTextDialog, jobRef]);

    const handleEditTrackingMobile = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit tracking mobile', 'Tracking mobile…', JobProperty.TrackingMobile, j.trackingMobile);
    }, [openTextDialog, jobRef]);

    const handleEditTrackingEmail = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit tracking email', 'Tracking email…', JobProperty.TrackingEmail, j.trackingEmail);
    }, [openTextDialog, jobRef]);

    const handleEditCustomJobName = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit job name', 'Job name…', JobProperty.CustomJobName, j.customJobName);
    }, [openTextDialog, jobRef]);

    // ── Missing Field Edit Handlers ────────────────────────────────
    const handleEditAmount = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit amount', 'Amount…', JobProperty.Amount, j.charge);
    }, [openTextDialog, jobRef]);

    const handleEditItems = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit items', 'Items…', JobProperty.Items, j.items);
    }, [openTextDialog, jobRef]);

    const handleEditClientCode = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit client code', 'Client code…', JobProperty.ClientCode, undefined);
    }, [openTextDialog, jobRef]);

    return {
        handleEditPodName,
        handleEditCompletedTime,
        handleStatusClick,
        handleSpeedClick,
        handleSizeClick,
        handleJobTypeClick,
        handleDgClassClick,
        handleLeaveClick,
        handleTrackingMethodClick,
        handleContactClick,
        handleClientClick,
        handleInActiveByClick,
        handleEditRefA,
        handleEditRefB,
        handleEditOurRef,
        handleEditConNote,
        handleEditWeight,
        handleEditTrackingMobile,
        handleEditTrackingEmail,
        handleEditCustomJobName,
        handleEditAmount,
        handleEditItems,
        handleEditClientCode,
    };
}
