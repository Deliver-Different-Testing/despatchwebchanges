/**
 * Routes a DispatchDialog confirmation to the right server call.
 *
 * Every surface that opens the dialog (job detail, job search, the dispatch page,
 * the job-list context menu, and the AngularJS Nationwide bridge) shares this so
 * the four targets can't drift apart again — Courier / Agent / NP each land on a
 * different endpoint with a different shape, which is what let NP rot into a
 * field write the server rejected.
 *
 * Returns the message to surface and how loud it should be; throws so the dialog can
 * render a failure inline. Callers own their own toast and cache invalidation.
 */

import {
    assignAgentToJob,
    assignNpAgentToJob,
    canAssignAgentToJob,
} from '../../../api/dispatchExecutorApi';
import {allocateJobs, reAllocateJobs} from '../../../api/jobListApi';
import {updateJobDetail} from '../../../api/jobDetailApi';
import {JobProperty} from '../../../types/enums/job-property.enum';
import {formatCurrency} from '../../../utils/currencyUtils';
import {findAgreedPrice} from './agreedPrice';
import type {DispatchConfirmation} from './types';

export interface DispatchTargetJob {
    id: number;
    jobNo: string;
    /** Present ⇒ the courier path re-allocates so the server releases the old courier. */
    assignedCourierId?: number;
}

export const FLIGHT_REQUIRED_MESSAGE =
    'A flight must be assigned to the flight portion before an agent can be assigned.';

export interface DispatchOutcome {
    message: string;
    /**
     * 'warning' when the assignment itself landed but the agent was not sent the
     * inbound-agent link — the operator needs to know the agent has no way in.
     */
    severity: 'success' | 'warning';
}

export async function executeDispatchConfirmation(
    job: DispatchTargetJob,
    {type, destination, emailSubject, emailNote, emailBody, includeStopJobs, awb, resend}: DispatchConfirmation,
): Promise<DispatchOutcome> {
    if (type === 'Agent') {
        if (!await canAssignAgentToJob(job.id)) {
            throw new Error(FLIGHT_REQUIRED_MESSAGE);
        }

        const agreedPrice = await findAgreedPrice(job.id, destination.id);
        const result = await assignAgentToJob(
            job.id, destination.id, includeStopJobs ?? false, emailSubject, emailNote, resend ?? false, emailBody,
            agreedPrice !== null,
        );
        const costNote = agreedCostNote(agreedPrice, result.agreedCost);

        // Sequenced after the assignment so a ConNote failure can't leave the job
        // unassigned. Mirrors the Nationwide flow this replaced.
        // The assignment has already landed, so an AWB failure is a warning, not a failed dispatch
        // (throwing would invite a retry that re-assigns and re-emails the agent).
        let awbNote = '';
        if (awb) {
            try {
                await updateJobDetail(job.id, JobProperty.ConNote, awb, false);
            } catch (error) {
                console.error('Failed to save AWB after agent assignment:', error);
                awbNote = ` — AWB ${awb} could not be saved, add it on the job`;
            }
        }

        const base = `Job ${job.jobNo} assigned to ${destination.text}${awbNote}${costNote.text}`;
        if (result.willEmail) {
            return {message: `${base} — inbound link emailed to ${result.agentEmail}`, severity: awbNote || costNote.warn ? 'warning' : 'success'};
        }
        if (result.status === 'NoAgentEmail') {
            return {message: `${base} — agent has no email on file, no link sent`, severity: 'warning'};
        }
        if (result.status === 'NoInboundUrl') {
            return {message: `${base} — inbound portal URL not configured, no link sent`, severity: 'warning'};
        }
        if (result.status === 'AlreadySent') {
            return {message: `${base} — agent already had the alert for this job, not sent again`, severity: awbNote || costNote.warn ? 'warning' : 'success'};
        }
        if (result.status === 'AlertsOff') {
            return {message: `${base} — agent alerts are switched off, no email sent`, severity: awbNote || costNote.warn ? 'warning' : 'success'};
        }
        return {message: `${base} — inbound link could not be sent`, severity: 'warning'};
    }

    if (type === 'NP') {
        await assignNpAgentToJob(job.id, destination.id);
        return {
            message: `Job ${job.jobNo} assigned to network partner ${destination.text}`,
            severity: 'success',
        };
    }

    if (job.assignedCourierId) {
        await reAllocateJobs(destination.id, [job.id]);
    } else {
        await allocateJobs(destination.id, [job.id]);
    }
    return {message: `Job ${job.jobNo} dispatched to ${destination.text}`, severity: 'success'};
}

function agreedCostNote(
    agreedPrice: number | null,
    outcome: {status: string} | null | undefined,
): {text: string; warn: boolean} {
    if (agreedPrice === null) return {text: '', warn: false};
    if (outcome?.status === 'Recorded') {
        return {text: ` — agreed price ${formatCurrency(agreedPrice)} recorded as the job cost`, warn: false};
    }
    return {text: ' — the agreed price could not be recorded, set the cost on the job', warn: true};
}
