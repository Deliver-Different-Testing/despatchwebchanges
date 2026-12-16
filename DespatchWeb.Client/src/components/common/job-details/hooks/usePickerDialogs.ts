import {useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {autocompleteSearch} from '../../../../api/jobDetailApi';
import type {ISuggestion} from '../../../../types/interfaces/job.interface';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';

interface UsePickerDialogsParams {
    jobRef: RefObject<IJob | undefined>;
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    tryRoutePartnerEdit: (field: string, value: unknown) => boolean;
    updateField: UseJobActionsOptions['updateField'];
}

export function usePickerDialogs({jobRef, refreshAndNotify, tryRoutePartnerEdit, updateField}: UsePickerDialogsParams) {
    const showSelectDialog = useCallback(async (
        items: Array<{id: number; text: string}>,
        fieldName: string,
        title: string,
        initialValue?: string | number | null,
        showCheckbox?: boolean,
        checkboxLabel?: string,
    ) => {
        const j = jobRef.current;
        if (!j) return false;
        const result = await (await loadDialog('Select')).showSelectDialog({
            title,
            fieldName,
            items,
            initialValue,
            showCheckbox,
            checkboxLabel,
        });
        if (!result) return false;

        // FromContactName writes to PickupFromContact, a free-text column on
        // TucJob — we want the contact's display name, not the lookup id the
        // dropdown surfaces by default. Every other select field routes an
        // id-typed FK column, so the default `result.value` is correct.
        const payload = fieldName === JobProperty.FromContactName ? result.text : result.value;

        // Partner-job manual fields (e.g. Speed, DG Class, Job Type) never
        // persist locally. The DG documentation side-effect drops off here —
        // a follow-up change request would need to be filed separately if
        // the counterparty wants both at once.
        if (tryRoutePartnerEdit(fieldName, payload)) return false;

        if (fieldName === JobProperty.DGClass && result.checkboxValue !== undefined) {
            await updateField({job: j, field: fieldName, value: payload, isRecurring: j.preBook});
            if (j.dgDocumentation !== result.checkboxValue) {
                await updateField({job: j, field: JobProperty.DGDocumentation, value: result.checkboxValue, isRecurring: j.preBook});
            }
        } else {
            await updateField({job: j, field: fieldName, value: payload, isRecurring: j.preBook});
        }
        await refreshAndNotify();
        return true;
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit, jobRef]);

    const showAutocompleteDialog = useCallback(async (
        url: string,
        placeholder: string,
        fieldName: string,
        title: string,
        existingItem?: ISuggestion,
        showRerateOption?: boolean,
    ) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('AutoComplete')).open(
            title,
            placeholder,
            (searchTerm: string) => autocompleteSearch(searchTerm, url),
            existingItem,
            showRerateOption,
        );
        if (!result) return;
        await updateField({job: j, field: fieldName, value: result.item.id, isRecurring: j.preBook});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, jobRef]);

    return {
        showSelectDialog,
        showAutocompleteDialog,
    };
}
