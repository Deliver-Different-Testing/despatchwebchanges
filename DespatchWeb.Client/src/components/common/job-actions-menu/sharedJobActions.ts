import type {JobAction} from './JobActionsMenu';
import {isAgentScopedSession} from '../../dialogs/dispatch-dialog/dispatchSession';
import {getSession} from '../../../api/session';
import type {DispatchJob} from '../../../types/dispatchJob';

/** Actions offered identically by the Dispatch and Nationwide job-detail menus. */
export const addStopAction: JobAction<'addStop'> = {id: 'addStop', label: 'Add stop', icon: 'pin_drop',
    available: job => job.isAgentJob};
export const accessorialChargesAction: JobAction<'accessorialCharges'> = {id: 'accessorialCharges', label: 'Accessorial charges', icon: 'receipt_long',
    available: job => !!job.accessorialChargeGroupId && !isAgentScopedSession()};
export const attachmentsAction: JobAction<'attachments'> = {id: 'attachments', label: 'Attachments', icon: 'cloud_upload',
    available: () => true};
export const addTaskAction: JobAction<'addTask'> = {id: 'addTask', label: 'Add task', icon: 'edit_calendar',
    available: () => true};
export const unlockAction: JobAction<'unlock'> = {id: 'unlock', label: 'Unlock job', icon: 'lock_open',
    available: job => !!job.locked && !job.invoiced};
export const lockAction: JobAction<'lock'> = {id: 'lock', label: 'Lock job', icon: 'lock',
    available: job => !job.locked && !job.invoiced};

/**
 * A return to sender can be booked for an ordinary point-to-point job: not void, not pre-booked, not an agent job,
 * not a split or multi-stop leg, and not a bulk row that has no live job yet. Needs the Book return action; the server
 * enforces it again.
 */
export interface ReturnableJob {
    void?: boolean;
    resolvedIsVoid?: boolean;
    preBook?: boolean;
    isAgentJob?: boolean;
    parentId?: number;
    isBulkJob?: boolean;
    linkedJobId?: number;
}

export const canReturnToSender = (job: ReturnableJob): boolean =>
    getSession().canBookReturn
    && !isAgentScopedSession()
    && !(job.resolvedIsVoid || job.void)
    && !job.preBook
    && !job.isAgentJob
    && !job.parentId
    && (!job.isBulkJob || !!job.linkedJobId);

export const returnToSenderAction: JobAction<'returnToSender'> = {id: 'returnToSender', label: 'Return to sender', icon: 'undo',
    available: canReturnToSender};
