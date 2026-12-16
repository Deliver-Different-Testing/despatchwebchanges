import {renderHook, act} from '@testing-library/react';
import {useJobStatusActions} from './useJobStatusActions';
import {clearSessionContext, setSessionContext} from '../../../../api/session';
import {sessionContextFixture} from '../../../../test/utils/sessionContextFixture';
import {toastService} from '../../../../services/toastService';
import {resetTestDialogs, testDialogs} from '../../../dialogs/testDialogRegistry';
import type {IJob} from '../JobDetails.types';

vi.mock('../../../dialogs/dialogRegistry', async () => (await import('../../../dialogs/testDialogRegistry')).createDialogRegistryMock());
vi.mock('../../../../api/jobDetailApi', () => ({
    getUndeliverableList: vi.fn().mockResolvedValue([{id: 1, text: 'No access'}]),
    getInternalStatusList: vi.fn(),
}));

const job = (overrides: Partial<IJob> = {}): IJob =>
    ({id: 5, jobNo: 'E5', void: false, preBook: false, isAgentJob: false, isBulkJob: false, parentId: 0, ...overrides}) as IJob;

const setup = (saved: boolean, j: IJob = job()) => {
    const showSelectDialog = vi.fn().mockResolvedValue(saved);
    const showToast = vi.fn();
    const refreshAndNotify = vi.fn().mockResolvedValue(undefined);
    const {result} = renderHook(() => useJobStatusActions({
        jobRef: {current: j}, refreshAndNotify, showSelectDialog, showToast, updateField: vi.fn(),
    }));
    return {result, showToast, refreshAndNotify};
};

describe('Undeliverable → Book a return to sender prompt', () => {
    const toast = vi.spyOn(toastService, 'showToast').mockImplementation(() => undefined);

    beforeEach(() => {
        toast.mockClear();
        resetTestDialogs();
        setSessionContext(sessionContextFixture({canBookReturn: true}));
    });
    afterEach(() => clearSessionContext());

    it('offers a dismissible prompt once the undeliverable location is saved', async () => {
        const {result} = setup(true);

        await act(async () => { await result.current.handleUndeliverableClick(); });

        expect(toast).toHaveBeenCalledWith(expect.stringContaining('Book a return to sender?'), 'info',
            expect.objectContaining({label: 'Book return'}));
    });

    it.each([
        ['the dialog was cancelled', false, true],
        ['the caller lacks the Book return action', true, false],
    ])('does not prompt when %s', async (_name, saved, canBookReturn) => {
        setSessionContext(sessionContextFixture({canBookReturn}));
        const {result} = setup(saved);

        await act(async () => { await result.current.handleUndeliverableClick(); });

        expect(toast).not.toHaveBeenCalled();
    });

    it('does not prompt for a job that cannot be returned', async () => {
        const {result} = setup(true, job({isAgentJob: true}));

        await act(async () => { await result.current.handleUndeliverableClick(); });

        expect(toast).not.toHaveBeenCalled();
    });

    it('opens Return to sender from the prompt and refreshes after booking', async () => {
        const open = vi.fn().mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 10, rateFailed: false});
        testDialogs.ReturnToSender = {open};
        const {result, showToast, refreshAndNotify} = setup(true);
        await act(async () => { await result.current.handleUndeliverableClick(); });

        const action = toast.mock.calls[0][2]!;
        await act(async () => { action.onClick(); });

        await vi.waitFor(() => expect(refreshAndNotify).toHaveBeenCalled());
        expect(open).toHaveBeenCalledWith({jobId: 5, jobNumber: 'E5'}, {showToast});
        expect(showToast).toHaveBeenCalledWith('Return E9 booked', 'success');
    });
});
