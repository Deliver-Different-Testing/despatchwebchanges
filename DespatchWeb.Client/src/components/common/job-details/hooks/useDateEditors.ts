import {useState, useCallback, useRef} from 'react';
import type {Dayjs} from 'dayjs';
import type {IJob} from '../JobDetails.types';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {formatDateForApi, formatLongDate} from '../../../../utils/dateUtils';
import type {DateCascadeFamilyMember} from '../../../../api/jobDetailApi';
import type {CascadeChoice} from '../../../dialogs/cascade-date-confirm-dialog';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import {PARTNER_GATED_DATETIME_FIELDS, DATE_CASCADE_FIELDS, emptyCascadeDialog} from './jobActionsHelpers';
import type {CascadeDialogState} from './jobActionsHelpers';

interface UseDateEditorsParams {
    checkForRateChanges: UseJobActionsOptions['checkForRateChanges'];
    isUsCustomer: UseJobActionsOptions['isUsCustomer'];
    jobRef: RefObject<IJob | undefined>;
    onRequestPartnerChange: UseJobActionsOptions['onRequestPartnerChange'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    showToast: UseJobActionsOptions['showToast'];
    updateField: UseJobActionsOptions['updateField'];
}

export function useDateEditors({checkForRateChanges, isUsCustomer, jobRef, onRequestPartnerChange, refreshAndNotify, showToast, updateField}: UseDateEditorsParams) {
    // ── Cascade Date Confirm Dialog ────────────────────────────────
    const [cascadeDialog, setCascadeDialog] = useState<CascadeDialogState>(emptyCascadeDialog);

    // Same promise-resolver pattern as the text dialog below — keeps the flow inline in
    // editDateAndTime rather than routing through a window-level dialog registry.
    const cascadeResolveRef = useRef<((choice: CascadeChoice | null) => void) | null>(null);

    const resolveCascade = useCallback((choice: CascadeChoice | null) => {
        const resolve = cascadeResolveRef.current;
        cascadeResolveRef.current = null;
        setCascadeDialog(emptyCascadeDialog);
        resolve?.(choice);
    }, []);

    const handleCascadeChoose = useCallback((choice: CascadeChoice) => resolveCascade(choice), [resolveCascade]);

    const handleCascadeCancel = useCallback(() => resolveCascade(null), [resolveCascade]);

    // ── Dialog Primitives ──────────────────────────────────────────
    const editDateAndTime = useCallback(async (field: string, title: string, dateTime?: Dayjs, timezone?: string | {text?: string}, allowClear?: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('EditDateTime')).showEditDateAndTimeDialog({
            title,
            fieldName: field,
            dateTime,
            defaultTimeZone: timezone,
            readOnly: !!j.locked,
            allowClear,
        });
        if (!result) return;
        // Clear: persist an empty value so the backend nulls the field (works on
        // active and archived jobs alike). No partner-gating — CompletedTime is
        // never a partner-managed field.
        if (result.cleared) {
            if (j.isBulkJob) {
                const {updateBulkJobDetail} = await import('../../../../api/jobDetailApi');
                await updateBulkJobDetail(j.id, result.fieldName, '', result.timezone);
            } else {
                const {updateJobDetail} = await import('../../../../api/jobDetailApi');
                await updateJobDetail(j.id, result.fieldName, '', j.preBook, result.timezone);
            }
            showToast(`${j.jobNo} updated`, 'success');
            await refreshAndNotify();
            return;
        }
        // Partner-job rated datetimes (Date / PuTime / DeliverBy / BookedTime)
        // never persist locally — forward to the locked change-request dialog
        // with the chosen value serialised to an offset-aware ISO string so
        // the counterparty sees the exact moment requested.
        if (j.isPartnerJob && onRequestPartnerChange && PARTNER_GATED_DATETIME_FIELDS.has(result.fieldName)) {
            const serialised = formatDateForApi(result.value as Dayjs, result.timezone);
            onRequestPartnerChange(result.fieldName, serialised, true);
            return;
        }
        if (j.isBulkJob) {
            const {updateBulkJobDetail} = await import('../../../../api/jobDetailApi');
            await updateBulkJobDetail(j.id, result.fieldName, result.value, result.timezone);
            showToast(`${j.jobNo} updated`, 'success');
            await refreshAndNotify();
            return;
        }

        const {updateJobDetail, getFamilyForDateChange} = await import('../../../../api/jobDetailApi');

        // Date edits on a family parent ask before moving the linked jobs. The family comes from
        // the server (not the cached related-jobs list) so what the user approves is exactly what
        // gets written, void/locked/partner legs already accounted for.
        let cascadeToChildren = false;
        if (DATE_CASCADE_FIELDS.has(result.fieldName)) {
            let family: DateCascadeFamilyMember[] = [];
            try {
                family = (await getFamilyForDateChange(j.id)).members;
            } catch {
                // Family lookup is advisory — fall through to a plain single-job edit.
            }

            if (family.some(m => m.cascadable)) {
                const choice = await new Promise<CascadeChoice | null>((resolve) => {
                    cascadeResolveRef.current = resolve;
                    setCascadeDialog({
                        open: true,
                        jobNumber: j.jobNo,
                        newDateLabel: formatLongDate(result.value as Dayjs, isUsCustomer),
                        members: family,
                    });
                });
                if (choice === null) return;
                cascadeToChildren = choice === 'all';
            }
        }

        const response = await updateJobDetail(
            j.id, result.fieldName, result.value, j.preBook, result.timezone, {cascadeToChildren});

        const updatedJobIds = response?.updatedJobIds ?? [j.id];
        const failedCount = response?.failedJobIds?.length ?? 0;
        if (failedCount > 0) {
            showToast(
                `Date updated on ${updatedJobIds.length} of ${updatedJobIds.length + failedCount} jobs`,
                'warning');
        } else if (cascadeToChildren && updatedJobIds.length > 1) {
            showToast(`${j.jobNo} and ${updatedJobIds.length - 1} linked jobs updated`, 'success');
        } else {
            showToast(`${j.jobNo} updated`, 'success');
        }

        await refreshAndNotify();

        // Nothing re-prices itself any more — surface every resulting price change for the user
        // to accept or decline. Silently swallowed when they lack the recalculate permission.
        // Manually-priced jobs are filtered out per-job, so a hand-priced parent must not
        // suppress the probe for its children.
        if (DATE_CASCADE_FIELDS.has(result.fieldName)) {
            await checkForRateChanges(updatedJobIds);
        }
    }, [showToast, refreshAndNotify, onRequestPartnerChange, isUsCustomer,
        checkForRateChanges, jobRef]);

    const editDate = useCallback(async (field: string, title: string, dateTime?: Dayjs, timezone?: string | {text?: string}) => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('EditDateTime')).showEditDateDialog({
            title,
            fieldName: field,
            dateTime,
            defaultTimeZone: timezone,
            readOnly: !!j.locked,
        });
        if (!result) return;
        // Partner-job rated dates route through the locked change-request
        // dialog instead of persisting locally.
        if (j.isPartnerJob && onRequestPartnerChange && PARTNER_GATED_DATETIME_FIELDS.has(result.fieldName)) {
            const serialised = formatDateForApi(result.value as Dayjs, result.timezone);
            onRequestPartnerChange(result.fieldName, serialised, true);
            return;
        }
        await updateField({job: j, field: result.fieldName, value: result.value, isRecurring: j.preBook, timezone: result.timezone});
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, onRequestPartnerChange, jobRef]);

    return {
        cascadeDialog,
        handleCascadeChoose,
        handleCascadeCancel,
        editDateAndTime,
        editDate,
    };
}
