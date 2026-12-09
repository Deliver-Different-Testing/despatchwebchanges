import {useState, useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {DaysOfWeek, DaysOfWeekHelpers} from '../../../../types/enums/days-of-week.enum';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {useDateEditors} from './useDateEditors';

interface UseRecurringActionsParams {
    editDate: ReturnType<typeof useDateEditors>['editDate'];
    jobRef: RefObject<IJob | undefined>;
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    updateField: UseJobActionsOptions['updateField'];
}

export function useRecurringActions({editDate, jobRef, refreshAndNotify, updateField}: UseRecurringActionsParams) {
    // Create-ahead backfill dialog state. Opened by handleInitialDaysChange
    // when the operator raises RecurringInitialDays. JobDetails renders the
    // dialog inline and wires closeCreateAheadBackfillDialog back to us.
    const [createAheadBackfillDialog, setCreateAheadBackfillDialog] = useState<{
        open: boolean;
        jobId: number;
        oldValue: number;
        newValue: number;
    }>({open: false, jobId: 0, oldValue: 0, newValue: 0});

    const closeCreateAheadBackfillDialog = useCallback(() => {
        setCreateAheadBackfillDialog((s) => ({...s, open: false}));
    }, []);

    // ── Recurring Job Handlers ─────────────────────────────────────
    const handleDaysOfWeekChange = useCallback(async (days: DaysOfWeek[]) => {
        const j = jobRef.current;
        if (!j) return;
        const daysValue = DaysOfWeekHelpers.arrayToBitwise(days);
        await updateField({job: j, field: JobProperty.DaysOfWeek, value: daysValue, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    const handleFrequencyChange = useCallback(async (frequency: number) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.Frequency, value: frequency, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    // Recurring Route assignment. null clears the assignment (operator
    // picks "None" in the dropdown). Empty string lands on the C#
    // RecurringJobRepository's null-check branch which sets RouteId to
    // NULL via ExecuteUpdate, cascading through the booking tree.
    const handleRouteChange = useCallback(async (routeId: number | null) => {
        const j = jobRef.current;
        if (!j) return;
        const value = routeId === null || routeId === undefined ? '' : String(routeId);
        await updateField({job: j, field: JobProperty.RouteId, value, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    // Route master flag on the recurring booking (route pay job: never sent to the phone, hidden from live lists).
    const handleRouteMasterChange = useCallback(async (isMaster: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.IsRouteMaster, value: isMaster, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    const handleHolidayOptionChange = useCallback(async (option: number) => {
        const j = jobRef.current;
        if (!j) return;
        await updateField({job: j, field: JobProperty.HolidayDelivery, value: option, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    // Persist a new RecurringInitialDays value on the parent recurring
    // template. When the value goes up, open the CreateAheadBackfillDialog
    // to plug the interim gap (dates from today + oldN + 1 through today +
    // newN that would have been materialised had the higher offset been in
    // force yesterday). When it goes down / stays, no dialog — we never
    // delete future jobs (per the README non-goal).
    const handleInitialDaysChange = useCallback(async (initialDays: number) => {
        const j = jobRef.current;
        if (!j) return;
        const oldValue = j.recurringInitialDays ?? 0;
        if (initialDays === oldValue) return;

        await updateField({
            job: j,
            field: JobProperty.RecurringInitialDays,
            value: initialDays,
            isRecurring: j.preBook,
        });
        await refreshAndNotify();

        if (initialDays > oldValue) {
            setCreateAheadBackfillDialog({
                open: true,
                jobId: j.id,
                oldValue,
                newValue: initialDays,
            });
        }
    }, [updateField, refreshAndNotify, jobRef]);

    const handleEditFirstDue = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.FirstDue, 'First due', j.firstDue);
    }, [editDate, jobRef]);

    const handleEditStopDate = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.StopDate, 'Stop date', j.stopDate);
    }, [editDate, jobRef]);

    const handleEditRestartDate = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        return editDate(JobProperty.RestartDate, 'Restart date', j.restartDate);
    }, [editDate, jobRef]);

    return {
        createAheadBackfillDialog,
        closeCreateAheadBackfillDialog,
        handleDaysOfWeekChange,
        handleFrequencyChange,
        handleRouteChange,
        handleRouteMasterChange,
        handleHolidayOptionChange,
        handleInitialDaysChange,
        handleEditFirstDue,
        handleEditStopDate,
        handleEditRestartDate,
    };
}
