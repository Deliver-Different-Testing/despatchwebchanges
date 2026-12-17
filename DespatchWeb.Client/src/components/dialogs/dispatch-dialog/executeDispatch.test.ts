/**
 * executeDispatchConfirmation tests
 *
 * The shared router every DispatchDialog caller uses. Each target lands on a
 * different endpoint, so this is where that mapping is pinned down.
 */

import type {Mock} from 'vitest';
vi.mock('../../../api/dispatchExecutorApi', () => ({
    canAssignAgentToJob: vi.fn(),
    assignAgentToJob: vi.fn(),
    assignNpAgentToJob: vi.fn(),
}));
vi.mock('../../../api/jobListApi', () => ({
    allocateJobs: vi.fn(),
    reAllocateJobs: vi.fn(),
}));
vi.mock('./agreedPrice', () => ({findAgreedPrice: vi.fn()}));
vi.mock('../../../api/jobDetailApi', () => ({
    updateJobDetail: vi.fn(),
}));

import {executeDispatchConfirmation, FLIGHT_REQUIRED_MESSAGE} from './executeDispatch';
import {findAgreedPrice} from './agreedPrice';
import {
    assignAgentToJob,
    assignNpAgentToJob,
    canAssignAgentToJob,
} from '../../../api/dispatchExecutorApi';
import {allocateJobs, reAllocateJobs} from '../../../api/jobListApi';
import {updateJobDetail} from '../../../api/jobDetailApi';
import {JobProperty} from '../../../types/enums/job-property.enum';

const mockCanAssign = canAssignAgentToJob as Mock;
const mockAssignAgent = assignAgentToJob as Mock;
const mockAssignNp = assignNpAgentToJob as Mock;
const mockAllocate = allocateJobs as Mock;
const mockReAllocate = reAllocateJobs as Mock;
const mockUpdateJobDetail = updateJobDetail as Mock;
const mockAgreedPrice = findAgreedPrice as Mock;

const job = {id: 42, jobNo: 'J042'};
const courier = {id: 101, text: 'ABC Couriers'};
const agent = {id: 201, text: 'AgentOne'};
const partner = {id: 301, text: 'PartnerCo'};

beforeEach(() => {
    vi.clearAllMocks();
    mockCanAssign.mockResolvedValue(true);
    mockAssignAgent.mockResolvedValue({status: 'Queued', agentEmail: 'a@b.c', willEmail: true});
    mockAssignNp.mockResolvedValue({success: true});
    mockAllocate.mockResolvedValue(undefined);
    mockReAllocate.mockResolvedValue(undefined);
    mockUpdateJobDetail.mockResolvedValue(undefined);
    mockAgreedPrice.mockResolvedValue(null);
});

describe('executeDispatchConfirmation', () => {
    describe('Courier', () => {
        it('allocates a fresh job and re-allocates one that already has a courier', async () => {
            await executeDispatchConfirmation(job, {type: 'Courier', destination: courier});
            expect(mockAllocate).toHaveBeenCalledWith(101, [42]);
            expect(mockReAllocate).not.toHaveBeenCalled();

            await executeDispatchConfirmation(
                {...job, assignedCourierId: 7},
                {type: 'Courier', destination: courier},
            );
            expect(mockReAllocate).toHaveBeenCalledWith(101, [42]);
        });
    });

    describe('Agent', () => {
        it('gates on a flight being assigned and never calls the assign endpoint when it fails', async () => {
            mockCanAssign.mockResolvedValue(false);

            await expect(executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .rejects.toThrow(FLIGHT_REQUIRED_MESSAGE);
            expect(mockAssignAgent).not.toHaveBeenCalled();
        });

        it('forwards the stop-job cascade and email overrides', async () => {
            await executeDispatchConfirmation(job, {
                type: 'Agent',
                destination: agent,
                emailSubject: 'Subject',
                emailNote: 'Body',
                includeStopJobs: true,
            });

            expect(mockAssignAgent).toHaveBeenCalledWith(42, 201, true, 'Subject', 'Body', false, undefined, false);
        });

        it('forwards Send again', async () => {
            await executeDispatchConfirmation(job, {type: 'Agent', destination: agent, emailSubject: 'S', emailNote: 'B', resend: true});

            expect(mockAssignAgent).toHaveBeenCalledWith(42, 201, false, 'S', 'B', true, undefined, false);
        });

        it('writes the AWB only after the assignment succeeds, and only when one was entered', async () => {
            await executeDispatchConfirmation(job, {type: 'Agent', destination: agent});
            expect(mockUpdateJobDetail).not.toHaveBeenCalled();

            await executeDispatchConfirmation(job, {type: 'Agent', destination: agent, awb: 'AWB-1'});
            expect(mockUpdateJobDetail).toHaveBeenCalledWith(42, JobProperty.ConNote, 'AWB-1', false);

            // A failed assignment must not leave a ConNote behind on an unassigned job.
            mockUpdateJobDetail.mockClear();
            mockAssignAgent.mockRejectedValue(new Error('assign blew up'));
            await expect(executeDispatchConfirmation(job, {type: 'Agent', destination: agent, awb: 'AWB-2'}))
                .rejects.toThrow('assign blew up');
            expect(mockUpdateJobDetail).not.toHaveBeenCalled();
        });

        it('reports an AWB save failure as a warning rather than a failed dispatch', async () => {
            mockAssignAgent.mockResolvedValue({status: 'Queued', agentEmail: 'a@b.c', willEmail: true});
            mockUpdateJobDetail.mockRejectedValue(new Error('conNote blew up'));
            vi.spyOn(console, 'error').mockImplementation(() => {});

            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent, awb: 'AWB-3'}))
                .toEqual({message: expect.stringContaining('AWB AWB-3 could not be saved'), severity: 'warning'});
        });

        it('reports what happened to the inbound-agent email', async () => {
            mockAssignAgent.mockResolvedValue({status: 'Queued', agentEmail: 'a@b.c', willEmail: true});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('inbound link emailed to a@b.c'), severity: 'success'});

            // The assignment landed, but the agent has no way into the job — that has to
            // read as a warning, not a clean success.
            mockAssignAgent.mockResolvedValue({status: 'NoAgentEmail', agentEmail: null, willEmail: false});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('no email on file'), severity: 'warning'});

            mockAssignAgent.mockResolvedValue({status: 'NoInboundUrl', agentEmail: null, willEmail: false});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('inbound portal URL not configured'), severity: 'warning'});

            mockAssignAgent.mockResolvedValue({status: 'Failed', agentEmail: null, willEmail: false});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('could not be sent'), severity: 'warning'});
        });

        it('treats an alert the agent already had, or alerts switched off, as a clean assignment', async () => {
            mockAssignAgent.mockResolvedValue({status: 'AlreadySent', agentEmail: 'a@b.c', willEmail: false});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('already had the alert'), severity: 'success'});

            mockAssignAgent.mockResolvedValue({status: 'AlertsOff', agentEmail: null, willEmail: false});
            expect(await executeDispatchConfirmation(job, {type: 'Agent', destination: agent}))
                .toEqual({message: expect.stringContaining('agent alerts are switched off'), severity: 'success'});
        });
    });

    describe('NP', () => {
        it('uses the dedicated network partner endpoint, not a courier allocation', async () => {
            const outcome = await executeDispatchConfirmation(job, {type: 'NP', destination: partner});

            expect(mockAssignNp).toHaveBeenCalledWith(42, 301);
            expect(mockAllocate).not.toHaveBeenCalled();
            expect(mockReAllocate).not.toHaveBeenCalled();
            expect(outcome).toEqual({
                message: 'Job J042 assigned to network partner PartnerCo',
                severity: 'success',
            });
        });
    });

    describe('Agent with an agreed price', () => {
        it('asks the server to record it and says so', async () => {
            mockAgreedPrice.mockResolvedValue(420);
            mockAssignAgent.mockResolvedValue({
                status: 'Queued', agentEmail: 'a@b.c', willEmail: true, agreedCost: {status: 'Recorded', amount: 420},
            });

            const outcome = await executeDispatchConfirmation(job, {type: 'Agent', destination: agent});

            expect(mockAgreedPrice).toHaveBeenCalledWith(42, 201);
            expect(mockAssignAgent).toHaveBeenCalledWith(42, 201, false, undefined, undefined, false, undefined, true);
            expect(outcome.message).toContain('agreed price $420.00 recorded as the job cost');
            expect(outcome.severity).toBe('success');
        });

        it('warns when the price could not be recorded', async () => {
            mockAgreedPrice.mockResolvedValue(420);
            mockAssignAgent.mockResolvedValue({
                status: 'Queued', agentEmail: 'a@b.c', willEmail: true, agreedCost: {status: 'Unavailable', amount: null},
            });

            const outcome = await executeDispatchConfirmation(job, {type: 'Agent', destination: agent});

            expect(outcome.message).toContain('the agreed price could not be recorded, set the cost on the job');
            expect(outcome.severity).toBe('warning');
        });

        it('records nothing when no price was chosen', async () => {
            await executeDispatchConfirmation(job, {type: 'Agent', destination: agent});

            expect(mockAssignAgent).toHaveBeenCalledWith(42, 201, false, undefined, undefined, false, undefined, false);
        });
    });
});
