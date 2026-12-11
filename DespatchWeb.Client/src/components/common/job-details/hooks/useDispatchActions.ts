import {useState, useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {
    sendToPartner,
} from '../../../../api/jobListApi';
import type {DispatchConfirmation, DispatchType} from '../../../dialogs/dispatch-dialog';
import type {ISuggestion} from '../../../../types/interfaces/job.interface';
import {toastService} from '../../../../services/toastService';
import {executeDispatchConfirmation} from '../../../dialogs/dispatch-dialog/executeDispatch';
import {errorMessageOf} from '../../../../utils/errorMessage';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';

interface UseDispatchActionsParams {
    dispatchJob: UseJobActionsOptions['dispatchJob'];
    isRecurringJob: UseJobActionsOptions['isRecurringJob'];
    jobRef: RefObject<IJob | undefined>;
    onChangeArchivedCourier: UseJobActionsOptions['onChangeArchivedCourier'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    updateField: UseJobActionsOptions['updateField'];
}

export function useDispatchActions({dispatchJob, isRecurringJob, jobRef, onChangeArchivedCourier, refreshAndNotify, updateField}: UseDispatchActionsParams) {
    // Universal dispatch dialog state. JobDetails renders the dialog inline and
    // wires its callbacks back through `dispatchDialogConfirmCourier` /
    // `dispatchDialogConfirmPartner`.
    const [dispatchDialog, setDispatchDialog] = useState<{open: boolean; initialType: DispatchType}>(
        {open: false, initialType: 'Courier'},
    );

    const closeDispatchDialog = useCallback(() => {
        setDispatchDialog((s) => ({...s, open: false}));
    }, []);

    // ── Field-Specific Handlers ────────────────────────────────────
    const handleCourierClick = useCallback(() => {
        // Archived jobs can't be re-dispatched — the allocate path only touches
        // live rows — so the courier click routes to the change-paid-courier flow.
        const j = jobRef.current;
        if (j?.isArchived && onChangeArchivedCourier) {
            onChangeArchivedCourier({id: j.id, jobNo: j.jobNo});
            return;
        }
        // Opens the universal DispatchDialog. JobDetails owns the render —
        // we just toggle state and supply the confirm callbacks below.
        setDispatchDialog({open: true, initialType: 'Courier'});
    }, [onChangeArchivedCourier, jobRef]);

    // Confirm: Courier / Agent / NP picked in the dispatch dialog. Routes the
    // write to the right server path:
    //   - Recurring tucJobBooking → updateField on CourierID / AgentId / NpAgentId
    //   - Non-recurring tucJob, type=Courier → dispatchJob (allocateJobs API)
    //   - Non-recurring tucJob, type=Agent → assignAgentToJob (flight gate + email)
    //   - Non-recurring tucJob, type=NP → assignNpAgentToJob (stamps NpAgentId)
    const dispatchDialogConfirmCourier = useCallback(async (
        {type, destination, emailSubject, emailNote, emailBody, includeStopJobs, awb, resend}: DispatchConfirmation,
    ) => {
        const j = jobRef.current;
        if (!j) return;

        // Live jobs take the dedicated endpoints via the shared executor — neither
        // JobProperty.AgentId nor JobProperty.NpAgentId is accepted for a tucJob, so a
        // field write here is exactly what used to make job-detail assignment fail.
        // Recurring bookings genuinely do support both fields and keep the field write.
        if ((type === 'Agent' || type === 'NP') && !isRecurringJob) {
            try {
                const {message, severity} = await executeDispatchConfirmation(
                    {id: j.id, jobNo: j.jobNo, assignedCourierId: j.assignedCourier?.id},
                    {type, destination, emailSubject, emailNote, emailBody, includeStopJobs, awb, resend},
                );
                await refreshAndNotify();
                setDispatchDialog((s) => ({...s, open: false}));
                if (severity === 'warning') {
                    toastService.showWarningToast(message);
                } else {
                    toastService.showSuccessToast(message);
                }
            } catch (err) {
                const message = errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again.");
                throw new Error(message, {cause: err});
            }
            return;
        }

        const targetField =
            type === 'Agent' ? JobProperty.AgentId :
            type === 'NP' ? JobProperty.NpAgentId :
            JobProperty.CourierID;

        try {
            if (!isRecurringJob && type === 'Courier') {
                await dispatchJob({job: j, courierId: destination.id});
            } else {
                await updateField({job: j, field: targetField, value: destination.id, isRecurring: j.preBook});
            }
            await refreshAndNotify();
            setDispatchDialog((s) => ({...s, open: false}));
        } catch (err) {
            const message = errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again.");
            throw new Error(message, {cause: err});
        }
    }, [isRecurringJob, dispatchJob, updateField, refreshAndNotify, jobRef]);

    // Unassign: clear the courier on a recurring job booking. Mirrors the
    // recurring branch of dispatchDialogConfirmCourier but sends an empty value,
    // which the server maps to a NULL CourierId (same clear-by-empty-string idiom
    // as the route field). Only wired for recurring jobs; the dialog gates the
    // affordance so this never runs for a live tucJob.
    const dispatchDialogUnassignCourier = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        try {
            await updateField({job: j, field: JobProperty.CourierID, value: '', isRecurring: j.preBook});
            await refreshAndNotify();
            setDispatchDialog((s) => ({...s, open: false}));
        } catch (err) {
            const message = errorMessageOf(err, 'Unassign failed');
            throw new Error(message, {cause: err});
        }
    }, [updateField, refreshAndNotify, jobRef]);

    // Confirm: DFRNT Partner picked in the dispatch dialog. Sends the job to the
    // partner with the agreed rate. Recurring + bulk + archived jobs disable
    // this radio at the dialog level — this callback only fires for standard
    // active non-archived tucJobs.
    //
    // The IM round-trip can take several seconds, so we close the dialog
    // synchronously and surface progress via a sticky loading toast that morphs
    // into success/error when the call resolves. The dispatcher is free to
    // continue working in the meantime.
    const dispatchDialogConfirmPartner = useCallback(async (
        partner: ISuggestion,
        agreedRate: number,
    ): Promise<void> => {
        const j = jobRef.current;
        if (!j) return;
        setDispatchDialog((s) => ({...s, open: false}));
        const toast = toastService.showLoadingToast(
            `Sending job ${j.jobNo} to ${partner.text}…`,
        );
        sendToPartner(j.id, partner.id, agreedRate)
            .then(async (result) => {
                if (!result.success) {
                    toast.update(
                        result.message || `Couldn't send job ${j.jobNo} to ${partner.text}. Try again.`,
                        'error',
                    );
                    return;
                }
                toast.update(
                    `Job ${j.jobNo} sent to ${partner.text} — tracking: ${result.trackingNumber}`,
                    'success',
                );
                await refreshAndNotify();
            })
            .catch((err: unknown) => {
                toast.update(errorMessageOf(err, `Couldn't send job ${j.jobNo} to ${partner.text}. Try again.`), 'error');
            });
    }, [refreshAndNotify, jobRef]);

    return {
        dispatchDialog,
        closeDispatchDialog,
        handleCourierClick,
        dispatchDialogConfirmCourier,
        dispatchDialogUnassignCourier,
        dispatchDialogConfirmPartner,
    };
}
