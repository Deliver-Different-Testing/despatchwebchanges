import {useState, useCallback} from 'react';
import type {Dayjs} from 'dayjs';
import type {IJob} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {saveRecurringFlight} from '../../../../api/jobDetailApi';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';

interface UseFlightActionsParams {
    jobRef: RefObject<IJob | undefined>;
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    updateField: UseJobActionsOptions['updateField'];
}

export function useFlightActions({jobRef, refreshAndNotify, updateField}: UseFlightActionsParams) {
    // Saved-flight dialog state (recurring flight bookings only). JobDetails
    // renders the dialog inline and wires `closeSavedFlightDialog` /
    // `savedFlightDialogConfirm` back to the hook.
    const [savedFlightDialog, setSavedFlightDialog] = useState<{
        open: boolean;
        bookingId: number;
        fromAirportId?: number;
        toAirportId?: number;
        currentValue?: string;
        departureDate?: Dayjs;
        showAirportPickers?: boolean;
    }>({open: false, bookingId: 0});

    const closeSavedFlightDialog = useCallback(() => {
        setSavedFlightDialog((s) => ({...s, open: false}));
    }, []);

    // ── Saved Flight (recurring flight bookings) ───────────────────
    const handleEditSavedFlight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        setSavedFlightDialog({
            open: true,
            bookingId: j.id,
            fromAirportId: j.fromAirportId,
            toAirportId: j.toAirportId,
            currentValue: j.savedFlightNumber,
            departureDate: j.nextDue ?? j.firstDue,
        });
    }, [jobRef]);

    // Opens the add-flight dialog for a recurring booking with no route yet.
    // The dialog collects From/To airports + flight number; on confirm we
    // persist all three so push-to-live auto-assign can match.
    const handleAddFlight = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        setSavedFlightDialog({
            open: true,
            bookingId: j.id,
            fromAirportId: j.fromAirportId,
            toAirportId: j.toAirportId,
            currentValue: j.savedFlightNumber,
            departureDate: j.nextDue ?? j.firstDue,
            showAirportPickers: true,
        });
    }, [jobRef]);

    const savedFlightDialogConfirm = useCallback(async (
        flightNumber: string,
        airports?: {fromAirportId: number; toAirportId: number},
    ) => {
        const j = jobRef.current;
        setSavedFlightDialog((s) => ({...s, open: false}));
        if (!j) return;
        if (airports) {
            // Route + flight saved together via the dedicated atomic endpoint.
            await saveRecurringFlight(j.id, airports.fromAirportId, airports.toAirportId, flightNumber);
        } else {
            await updateField({job: j, field: JobProperty.SavedFlightNumber, value: flightNumber, isRecurring: true});
        }
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    return {
        savedFlightDialog,
        closeSavedFlightDialog,
        handleEditSavedFlight,
        handleAddFlight,
        savedFlightDialogConfirm,
    };
}
