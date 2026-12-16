import {bookReturnForJob, runSharedJobAction} from './jobActionDialogs';
import {resetTestDialogs, testDialogs} from '../components/dialogs/testDialogRegistry';
import type {DispatchJob} from '../types/dispatchJob';

vi.mock('../components/dialogs/dialogRegistry', async () => (await import('../components/dialogs/testDialogRegistry')).createDialogRegistryMock());

const job = (overrides: Partial<DispatchJob> = {}): DispatchJob =>
    ({id: 5, jobNo: 'E5', parentId: 0, isAgentJob: false, isBulkJob: false, isArchived: false, ...overrides}) as DispatchJob;

describe('bookReturnForJob', () => {
    const open = vi.fn();
    const showToast = vi.fn();
    const refreshDetail = vi.fn();
    const refreshLists = vi.fn();
    const openJob = vi.fn();

    beforeEach(() => {
        vi.clearAllMocks();
        resetTestDialogs();
        testDialogs.ReturnToSender = {open};
    });

    it('opens the dialog for the live job behind a bulk row and opens the booked return', async () => {
        open.mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 20, rateFailed: false});

        await bookReturnForJob(job({id: 700, isBulkJob: true, linkedJobId: 77}), {showToast, refreshDetail, refreshLists, openJob});

        expect(open).toHaveBeenCalledWith({jobId: 77, jobNumber: 'E5'}, {showToast});
        expect(showToast).toHaveBeenCalledWith('Return E9 booked', 'success');
        expect(refreshLists).toHaveBeenCalled();
        expect(refreshDetail).toHaveBeenCalled();
        expect(openJob).toHaveBeenCalledWith(9);
    });

    it('warns that the return still needs a price when rating failed', async () => {
        open.mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 0, rateFailed: true});

        await bookReturnForJob(job(), {showToast, refreshDetail, refreshLists});

        expect(showToast).toHaveBeenCalledWith('Return E9 booked, but it could not be priced. Reprice it from the job.', 'warning');
    });

    it('shows the server warning when the return was created but a later step failed', async () => {
        open.mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 20, rateFailed: false, message: 'Return E9 was created but could not write the job notes. Check it before dispatching.'});

        await bookReturnForJob(job(), {showToast, refreshDetail, refreshLists});

        expect(showToast).toHaveBeenCalledWith(expect.stringContaining('Check it before dispatching'), 'warning');
        expect(showToast).not.toHaveBeenCalledWith('Return E9 booked', 'success');
    });

    it('does nothing when the dialog is cancelled', async () => {
        open.mockResolvedValue(null);

        await bookReturnForJob(job(), {showToast, refreshDetail, refreshLists, openJob});

        expect(showToast).not.toHaveBeenCalled();
        expect(refreshLists).not.toHaveBeenCalled();
        expect(openJob).not.toHaveBeenCalled();
    });

    it('is run by the shared action handler', async () => {
        open.mockResolvedValue(null);

        const handled = await runSharedJobAction('returnToSender', job(), {showToast, refreshDetail, refreshLists});

        expect(handled).toBe(true);
        expect(open).toHaveBeenCalled();
    });
});
