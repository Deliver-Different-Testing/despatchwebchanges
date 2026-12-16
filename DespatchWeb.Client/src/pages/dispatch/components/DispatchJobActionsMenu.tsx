import React from 'react';
import {JobActionsMenu, type JobAction} from '../../../components/common/job-actions-menu/JobActionsMenu';
import type {DispatchJob} from '../../../types/dispatchJob';
import {accessorialChargesAction, addStopAction, addTaskAction, attachmentsAction, lockAction, returnToSenderAction, unlockAction} from '../../../components/common/job-actions-menu/sharedJobActions';
import {isAgentScopedSession} from '../../../components/dialogs/dispatch-dialog/dispatchSession';

/**
 * Job-detail action menu for the React dispatch page, rendered as an overflow
 * (kebab) menu in the Job Detail panel header. Mirrors the V1
 * `md-fab-speed-dial` in `wwwroot/app/components/home/home.template.html:78-156`;
 * availability conditions match the AngularJS `ng-if`s.
 *
 * Add Stop and Close Task are intentionally omitted from V1: Add Stop has no
 * React-native flow yet, and Close Task was a dead button (`closeSupport` was
 * never defined).
 */

export type DispatchJobActionId =
    | 'dispatch'
    | 'addStop'
    | 'accessorialCharges'
    | 'attachments'
    | 'addTask'
    | 'lock'
    | 'unlock'
    | 'split'
    | 'swapPod'
    | 'returnToSender';

export interface DispatchJobActionsMenuProps {
    currentJob?: DispatchJob;
    onAction?: (actionId: DispatchJobActionId, job: DispatchJob) => void;
}

const ACTIONS: JobAction<DispatchJobActionId>[] = [
    {id: 'dispatch', label: 'Dispatch to courier', icon: 'send_to_mobile',
        available: job => !job.isBulkJob && !job.preBook},
    addStopAction,
    accessorialChargesAction,
    attachmentsAction,
    addTaskAction,
    unlockAction,
    lockAction,
    {id: 'split', label: 'Split job', icon: 'shuffle',
        available: job => !!job.allowSplit && !isAgentScopedSession()},
    {id: 'swapPod', label: 'Swap POD', icon: 'swap_calls',
        available: job => !!job.done && !job.isBulkJob && !job.preBook},
    returnToSenderAction,
];

export const DispatchJobActionsMenu: React.FC<DispatchJobActionsMenuProps> = ({currentJob, onAction}) => (
    <JobActionsMenu actions={ACTIONS} currentJob={currentJob} onAction={onAction}/>
);
