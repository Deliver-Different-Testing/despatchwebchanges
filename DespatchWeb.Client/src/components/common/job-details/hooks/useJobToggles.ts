import {useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {formatDateForApi} from '../../../../utils/dateUtils';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {useTextDialog} from './useTextDialog';

interface UseJobTogglesParams {
    invalidateJobLists: UseJobActionsOptions['invalidateJobLists'];
    invalidatePhotos: UseJobActionsOptions['invalidatePhotos'];
    isRecurringJob: UseJobActionsOptions['isRecurringJob'];
    jobRef: RefObject<IJob | undefined>;
    openTextDialogAsync: ReturnType<typeof useTextDialog>['openTextDialogAsync'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    showToast: UseJobActionsOptions['showToast'];
    tryRoutePartnerEdit: (field: string, value: unknown) => boolean;
    updateField: UseJobActionsOptions['updateField'];
    updatePod: UseJobActionsOptions['updatePod'];
}

export function useJobToggles({invalidateJobLists, invalidatePhotos, isRecurringJob, jobRef, openTextDialogAsync, refreshAndNotify, showToast, tryRoutePartnerEdit, updateField, updatePod}: UseJobTogglesParams) {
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
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit, jobRef]);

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
    }, [updateField, refreshAndNotify, invalidateJobLists, jobRef]);

    const handleActiveClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Active, value: !j.active, isRecurring: true});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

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
                defaultTimeZone: current.deliveryTimeZone?.text,
            });
            if (!result?.value) {
                showToast('Enter a POD time to close this job.', 'warning');
                return null;
            }
            return formatDateForApi(result.value, current.deliveryTimeZone?.text);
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
    }, [isRecurringJob, openTextDialogAsync, updatePod, refreshAndNotify, invalidatePhotos, showToast, jobRef]);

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
    }, [updateField, refreshAndNotify, markJobAsDone, showToast, jobRef]);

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
    }, [updateField, refreshAndNotify, showToast, jobRef]);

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
    }, [updateField, refreshAndNotify, showToast, jobRef]);

    const handlePrivateResChange = useCallback(async (isResidential: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        if (j.isBulkJob) {
            showToast("Deliver to private residential isn't available for scheduled jobs.", 'warning');
            return;
        }
        await updateField({job: j, field: JobProperty.DeliverToPrivateRes, value: isResidential, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, showToast, jobRef]);

    return {
        handleToggleProperty,
        handleVoidClick,
        handleActiveClick,
        markJobAsDone,
        handleDoneClick,
        handleTailLiftPuClick,
        handleTailLiftDoClick,
        handlePrivateResChange,
    };
}
