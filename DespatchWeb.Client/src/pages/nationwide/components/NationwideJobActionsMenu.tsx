import React from 'react';
import {JobActionsMenu, type JobAction} from '../../../components/common/job-actions-menu/JobActionsMenu';
import type {DispatchJob} from '../../../types/dispatchJob';
import {accessorialChargesAction, addStopAction, addTaskAction, attachmentsAction, lockAction, returnToSenderAction, unlockAction} from '../../../components/common/job-actions-menu/sharedJobActions';

/**
 * Job-detail action menu for the React Nationwide page, rendered as an overflow
 * (kebab) menu in the Job Detail panel header.
 *
 * Unlike Dispatch's FAB, Nationwide has no generic "Dispatch to courier" action
 * (dispatch happens through the flight/agent widget) and no Split/Swap POD
 * actions, so this menu is a subset of DispatchJobActionsMenu.
 */

export type NationwideJobActionId =
    | 'addStop'
    | 'accessorialCharges'
    | 'attachments'
    | 'addTask'
    | 'lock'
    | 'unlock'
    | 'returnToSender';

export interface NationwideJobActionsMenuProps {
    currentJob?: DispatchJob;
    onAction?: (actionId: NationwideJobActionId, job: DispatchJob) => void;
}

const ACTIONS: JobAction<NationwideJobActionId>[] = [
    addStopAction,
    accessorialChargesAction,
    attachmentsAction,
    addTaskAction,
    unlockAction,
    lockAction,
    returnToSenderAction,
];

export const NationwideJobActionsMenu: React.FC<NationwideJobActionsMenuProps> = ({currentJob, onAction}) => (
    <JobActionsMenu actions={ACTIONS} currentJob={currentJob} onAction={onAction}/>
);
