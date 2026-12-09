import {useCallback, useState} from 'react';
import {useDisclosure} from '@mantine/hooks';
import type {DispatchJob, JobListPanelProps} from '../../types/dispatchJob';
import {
    addRestoreEvent,
    allocateJobs,
    bulkUpdateReadStatus,
    restoreJobs,
    getRestorePodImpact,
} from '../../api/jobListApi';
import {useMultiSelect} from '../../hooks/useMultiSelect';
import {queryClient, queryKeys} from '../../api/queryClient';
import type {DispatchConfirmation} from '../dialogs/dispatch-dialog';
import {assignAgentToJobs, assignNpAgentToJobs} from '../../api/dispatchExecutorApi';
import type {RestorePodImpactSummary} from '../dialogs/restore-confirmation-dialog';
import {needsRestoreConfirmation, summarisePodImpact} from '../../services/restorePodImpact';
import {errorMessageOf} from '../../utils/errorMessage';
import {pluralise} from '../../utils/pluralise';

export function useJobListBulkActions(
    jobs: DispatchJob[],
    multiSelect: ReturnType<typeof useMultiSelect>,
    showToast: JobListPanelProps['showToast'],
    refresh: () => void,
) {
    // ── Bulk action handlers ───────────────────────────────────────────

    const [bulkRestoreConfirm, setBulkRestoreConfirm] = useState<RestorePodImpactSummary | null>(null);
    const [bulkRestoreChecking, setBulkRestoreChecking] = useState(false);

    // A bulk ("scheduled") row's id is a BulkJobId, which the live-job endpoints would read as an
    // unrelated tucJob: read status goes to the job it generated, and live-only actions skip it.
    const selectedLiveJobIds = useCallback(
        () => [...multiSelect.selectedIds].filter(id => !jobs.find(j => j.id === id)?.isBulkJob),
        [multiSelect.selectedIds, jobs],
    );
    // Archived jobs live only in the archive tables and restore operates on live (tucJob) rows,
    // so restoring one silently no-ops — exclude them.
    const selectedRestorableIds = useCallback(
        () => selectedLiveJobIds().filter(id => !jobs.find(j => j.id === id)?.isArchived),
        [selectedLiveJobIds, jobs],
    );
    // A scheduled row not yet sent to live has no job to carry its read status, so it is skipped.
    const selectedReadStatusIds = useCallback(
        () => [...multiSelect.selectedIds].flatMap(id => {
            const job = jobs.find(j => j.id === id);
            if (!job?.isBulkJob) return [id];
            return job.linkedJobId != null ? [job.linkedJobId] : [];
        }),
        [multiSelect.selectedIds, jobs],
    );

    const performBulkRestore = useCallback(async (removeCapturedImages = false) => {
        const ids = selectedRestorableIds();
        if (ids.length === 0) {
            showToast("Archived and scheduled jobs can't be restored", 'warning');
            return;
        }
        try {
            await Promise.all(ids.map(id => addRestoreEvent(id)));
            await restoreJobs(ids, removeCapturedImages);
            showToast(`${ids.length} ${pluralise(ids.length, 'job')} restored`, 'success');
            multiSelect.clear();
            // Invalidate job detail (and related/photos) so an open detail panel reflects the
            // reset status, then refresh the list.
            await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't restore the jobs. Check your connection and try again."), 'error');
        }
    }, [multiSelect, showToast, selectedRestorableIds, refresh]);

    const handleBulkRestore = useCallback(async () => {
        const restorableIds = selectedRestorableIds();
        if (restorableIds.length === 0) {
            showToast("Archived and scheduled jobs can't be restored", 'warning');
            return;
        }
        if (bulkRestoreChecking) return;

        // Restoring re-opens a completed job and always clears the POD name, so find out what it
        // would cost before doing it. A failed check falls back to confirming completed jobs only.
        setBulkRestoreChecking(true);
        let summary: RestorePodImpactSummary = {jobsWithPodName: 0, imageCount: 0};
        try {
            summary = summarisePodImpact(await getRestorePodImpact(restorableIds));
        } catch {
            // Never block a restore on the pre-check.
        } finally {
            setBulkRestoreChecking(false);
        }

        const anyCompleted = restorableIds.some(id => jobs.find(j => j.id === id)?.done);
        if (needsRestoreConfirmation(anyCompleted, summary)) {
            setBulkRestoreConfirm(summary);
            return;
        }
        void performBulkRestore();
    }, [jobs, performBulkRestore, showToast, bulkRestoreChecking, selectedRestorableIds]);

    const handleBulkMarkRead = useCallback(async () => {
        const ids = selectedReadStatusIds();
        if (ids.length === 0) {
            showToast("Scheduled jobs that haven't been sent to live can't be marked as read", 'warning');
            return;
        }
        try {
            await bulkUpdateReadStatus(ids, true);
            showToast(`${ids.length} ${pluralise(ids.length, 'job')} marked as read`, 'success');
            multiSelect.clear();
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't mark the jobs as read. Check your connection and try again."), 'error');
        }
    }, [multiSelect, showToast, selectedReadStatusIds, refresh]);

    const handleBulkMarkUnread = useCallback(async () => {
        const ids = selectedReadStatusIds();
        if (ids.length === 0) {
            showToast("Scheduled jobs that haven't been sent to live can't be marked as unread", 'warning');
            return;
        }
        try {
            await bulkUpdateReadStatus(ids, false);
            showToast(`${ids.length} ${pluralise(ids.length, 'job')} marked as unread`, 'success');
            multiSelect.clear();
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't mark the jobs as unread. Check your connection and try again."), 'error');
        }
    }, [multiSelect, showToast, selectedReadStatusIds, refresh]);

    // Bulk dispatch dialog state. The universal DispatchDialog is rendered at the
    // panel level so the toolbar's "Dispatch" button just toggles open=true.
    const [bulkDispatchOpen, {open: openBulkDispatch, close: closeBulkDispatch}] = useDisclosure(false);
    const handleBulkDispatchClick = useCallback(() => {
        if (multiSelect.selectCount > 0) openBulkDispatch();
    }, [multiSelect.selectCount, openBulkDispatch]);

    const handleBulkDispatchCourier = useCallback(async (
        {type, destination, emailSubject, emailNote, resend}: DispatchConfirmation,
    ) => {
        const ids = selectedLiveJobIds();
        if (ids.length === 0) {
            throw new Error("Scheduled jobs can't be dispatched. Send them to live first.");
        }
        try {
            let message: string;
            let severity: 'success' | 'warning' = 'success';

            if (type === 'Agent' || type === 'NP') {
                // Server-side batches so one job failing its flight gate reports rather
                // than aborting the rest — and so the agent email fires once per job.
                const result = type === 'Agent'
                    ? await assignAgentToJobs(ids, destination.id, false, emailSubject, emailNote, resend ?? false)
                    : await assignNpAgentToJobs(ids, destination.id);

                const noun = type === 'Agent' ? 'agent' : 'network partner';
                message = `${result.assigned} ${pluralise(result.assigned, 'job')} assigned to ${noun} ${destination.text}`;

                if (result.failed > 0) {
                    const reasons = [...new Set(
                        result.results.filter((r) => !r.succeeded && r.failureReason).map((r) => r.failureReason),
                    )].join('; ');
                    message = `${message} — ${result.failed} failed: ${reasons}`;
                    severity = 'warning';
                }
            } else {
                await allocateJobs(destination.id, ids);
                message = `${ids.length} ${pluralise(ids.length, 'job')} dispatched to ${destination.text}`;
            }

            showToast(message, severity);
            closeBulkDispatch();
            multiSelect.clear();
            await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
            refresh();
        } catch (err) {
            // Re-throw so the dialog surfaces the error inline.
            const message = errorMessageOf(err, "Couldn't dispatch the jobs. Check your connection and try again.");
            throw new Error(message, {cause: err});
        }
    }, [multiSelect, showToast, closeBulkDispatch, selectedLiveJobIds, refresh]);

    // Bulk DFRNT Partner is disabled in the dialog (per-job rates required),
    // so this should never fire — but the dialog still needs the prop.
    const handleBulkSendToPartner = useCallback(async () => {
        throw new Error("DFRNT Partner can't be used for bulk dispatch. Dispatch these jobs one at a time.");
    }, []);

    const handleJobDispatch = useCallback(async (
        job: DispatchJob,
        courierId: number,
        courierName: string,
    ) => {
        try {
            await allocateJobs(courierId, [job.id]);
            showToast(`Dispatched to ${courierName}`, 'success');
            // Refresh data — invalidate job detail so the detail panel updates too
            await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again."), 'error');
        }
    }, [showToast, refresh]);

    return {
        bulkRestoreConfirm, setBulkRestoreConfirm, performBulkRestore,
        handleBulkRestore, handleBulkMarkRead, handleBulkMarkUnread,
        bulkDispatchOpen, closeBulkDispatch, handleBulkDispatchClick,
        handleBulkDispatchCourier, handleBulkSendToPartner, handleJobDispatch,
    };
}
