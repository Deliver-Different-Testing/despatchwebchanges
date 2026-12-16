import {useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {NOTIFY_OPTIONS, ACCEPTED_OPTIONS} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {getUndeliverableList, getInternalStatusList} from '../../../../api/jobDetailApi';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {usePickerDialogs} from './usePickerDialogs';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {getSession} from '../../../../api/session';
import {toastService} from '../../../../services/toastService';

interface UseJobStatusActionsParams {
    jobRef: RefObject<IJob | undefined>;
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    showSelectDialog: ReturnType<typeof usePickerDialogs>['showSelectDialog'];
    showToast: UseJobActionsOptions['showToast'];
    updateField: UseJobActionsOptions['updateField'];
}

const offersReturnToSender = (j: IJob): boolean =>
    getSession().canBookReturn && !j.void && !j.preBook && !j.isAgentJob && !j.parentId && (!j.isBulkJob || !!j.linkedJobId);

async function bookReturn(
    j: IJob,
    showToast: UseJobActionsOptions['showToast'],
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'],
): Promise<void> {
    const result = await (await loadDialog('ReturnToSender')).open({jobId: j.linkedJobId ?? j.id, jobNumber: j.jobNo}, {showToast});
    if (!result) return;
    if (result.rateFailed) showToast(`Return ${result.jobNumber} booked, but it could not be priced. Reprice it from the job.`, 'warning');
    else showToast(`Return ${result.jobNumber} booked`, 'success');
    await refreshAndNotify();
}

export function useJobStatusActions({jobRef, refreshAndNotify, showSelectDialog, showToast, updateField}: UseJobStatusActionsParams) {
    // ── Lock/Unlock ────────────────────────────────────────────────
    const handleLockToggle = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Locked, value: !j.locked, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    // ── Notify / Accepted ──────────────────────────────────────────
    const handleNotifyClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showSelectDialog(NOTIFY_OPTIONS, JobProperty.NotifiedType, 'Notified', j.notifiedName);
    }, [showSelectDialog, jobRef]);

    const handleAcceptedClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        await showSelectDialog(ACCEPTED_OPTIONS, JobProperty.AcceptedType, 'Accepted', j.acceptedName);
    }, [showSelectDialog, jobRef]);

    // ── Undeliverable ──────────────────────────────────────────────
    const handleUndeliverableClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const list = await getUndeliverableList();
        const saved = await showSelectDialog(list, JobProperty.UndeliverableLocationID, 'Undeliverable location', null);
        if (!saved || !offersReturnToSender(j)) return;
        toastService.showToast(`${j.jobNo} is undeliverable. Book a return to sender?`, 'info', {
            label: 'Book return',
            onClick: () => void bookReturn(j, showToast, refreshAndNotify),
        });
    }, [showSelectDialog, jobRef, showToast, refreshAndNotify]);

    // ── Internal Status ────────────────────────────────────────────
    const handleInternalStatusClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const list = await getInternalStatusList();
        const items = list.map(s => ({id: s.id, text: s.text}));
        await showSelectDialog(items, JobProperty.InternalStatusID, 'Internal status', j.internalStatusId ?? null);
    }, [showSelectDialog, jobRef]);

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
    }, [showToast, refreshAndNotify, jobRef]);

    return {
        handleLockToggle,
        handleNotifyClick,
        handleAcceptedClick,
        handleUndeliverableClick,
        handleInternalStatusClick,
        handlePushToLive,
    };
}
