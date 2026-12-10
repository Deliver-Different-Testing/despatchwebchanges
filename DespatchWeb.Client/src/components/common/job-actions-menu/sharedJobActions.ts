import type {JobAction} from './JobActionsMenu';
import {isAgentScopedSession} from '../../dialogs/dispatch-dialog/dispatchSession';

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
