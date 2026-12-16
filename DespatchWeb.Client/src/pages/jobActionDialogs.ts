import type {DispatchJob} from '../types/dispatchJob';
import type {ShowToastFn} from '../services/toastService';
import {loadDialog} from '../components/dialogs/dialogRegistry';
import {openAddEventDialog} from '../components/dialogs/add-event-dialog';
import {lockTargetFor, setJobLocked} from '../api/jobListApi';
import {pendingChangeMessage} from '../utils/pendingChangeMessage';

/** A bulk row's own `id` is a BulkJobId; every job-keyed action must target the live job behind it. */
const liveJobId = (job: DispatchJob): number => job.linkedJobId ?? job.id;

/** Resolves false without opening anything when the job has no accessorial charge group. */
export async function openAccessorialChargesForJob(job: DispatchJob, showToast: ShowToastFn): Promise<boolean> {
    if (!job.accessorialChargeGroupId) return false;
    await (await loadDialog('AccessorialCharges')).open({
        job: {
            id: liveJobId(job),
            accessorialChargeGroupId: job.accessorialChargeGroupId,
            amount: job.amount,
            weight: job.weight,
            quantity: job.quantity,
        },
        toastService: {showToast},
    });
    return true;
}

export async function openAttachmentsForJob(job: DispatchJob): Promise<void> {
    await (await loadDialog('JobFileUpload')).open(liveJobId(job));
}

export async function openAddTaskForJob(job: DispatchJob, showToast: ShowToastFn): Promise<void> {
    await openAddEventDialog({
        job: {id: liveJobId(job), jobNo: job.jobNo, client: job.client ?? '', clientId: job.clientId},
        toastService: {showToast},
    });
}

export interface SharedJobActionContext {
    showToast: ShowToastFn;
    refreshDetail: () => void;
    refreshLists: () => unknown;
    /** Opens a job in the page's detail panel; used to show a return once it is booked. */
    openJob?: (jobId: number) => void;
}

/** Opens Return to sender for the job, then refreshes and opens the return it booked. */
export async function bookReturnForJob(
    job: DispatchJob,
    {showToast, refreshDetail, refreshLists, openJob}: SharedJobActionContext,
): Promise<void> {
    const result = await (await loadDialog('ReturnToSender')).open({jobId: liveJobId(job), jobNumber: job.jobNo}, {showToast});
    if (!result) return;
    if (result.message) showToast(result.message, 'warning');
    else if (result.rateFailed) showToast(`Return ${result.jobNumber} booked, but it could not be priced. Reprice it from the job.`, 'warning');
    else showToast(`Return ${result.jobNumber} booked`, 'success');
    await refreshLists();
    refreshDetail();
    openJob?.(result.jobId);
}

/** Runs the job actions every page handles the same way; resolves false for any other action. */
export async function runSharedJobAction(
    actionId: string,
    job: DispatchJob,
    context: SharedJobActionContext,
): Promise<boolean> {
    const {showToast, refreshDetail, refreshLists} = context;
    switch (actionId) {
        case 'returnToSender':
            await bookReturnForJob(job, context);
            return true;

        case 'accessorialCharges':
            if (await openAccessorialChargesForJob(job, showToast)) refreshDetail();
            return true;

        case 'attachments':
            await openAttachmentsForJob(job);
            refreshDetail();
            return true;

        case 'addTask':
            await openAddTaskForJob(job, showToast);
            return true;

        case 'lock':
        case 'unlock': {
            const locked = actionId === 'lock';
            const target = lockTargetFor(job);
            if (!target) {
                showToast(`${job.jobNo} has no live job yet, so there's nothing to ${actionId}.`, 'warning');
                return true;
            }
            const response = await setJobLocked(target.jobId, locked, target.isRecurring);
            if (response?.pending) showToast(pendingChangeMessage(job.jobNo), 'info');
            else showToast(`${job.jobNo} ${locked ? 'locked' : 'unlocked'}`, 'success');
            await refreshLists();
            refreshDetail();
            return true;
        }

        default:
            return false;
    }
}
