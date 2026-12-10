import {useState, useCallback, useRef} from 'react';
import type {IJob} from '../JobDetails.types';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import {emptyTextDialog} from './jobActionsHelpers';
import type {TextDialogState} from './jobActionsHelpers';

interface UseTextDialogParams {
    jobRef: RefObject<IJob | undefined>;
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    tryRoutePartnerEdit: (field: string, value: unknown) => boolean;
    updateField: UseJobActionsOptions['updateField'];
}

export function useTextDialog({jobRef, refreshAndNotify, tryRoutePartnerEdit, updateField}: UseTextDialogParams) {
    // ── Text Dialog ────────────────────────────────────────────────
    const [textDialog, setTextDialog] = useState<TextDialogState>(emptyTextDialog);

    const textDialogRef = useRef(textDialog);

    textDialogRef.current = textDialog;

    // Resolve/reject refs for promise-based text dialog (openTextDialogAsync)
    const textDialogResolveRef = useRef<((value: string | null) => void) | null>(null);

    const openTextDialog = useCallback((
        title: string,
        label: string,
        field: string,
        initialValue: string | number | undefined,
        okLabel?: string,
        onSubmitExtra?: () => void,
        allowClear?: boolean,
    ) => {
        setTextDialog({
            open: true,
            title,
            label,
            initialValue: initialValue?.toString() ?? '',
            field,
            okLabel,
            onSubmitExtra,
            allowClear,
        });
    }, []);

    /** Promise-based wrapper around the text dialog. Resolves with entered value, or null on cancel. */
    const openTextDialogAsync = useCallback((
        title: string,
        label: string,
        field: string,
        initialValue: string,
        okLabel?: string,
    ): Promise<string | null> => {
        return new Promise((resolve) => {
            textDialogResolveRef.current = resolve;
            setTextDialog({
                open: true,
                title,
                label,
                initialValue,
                field,
                okLabel,
            });
        });
    }, []);

    const handleTextDialogSubmit = useCallback(async (value: string) => {
        const j = jobRef.current;
        if (!j) return;
        const dialog = textDialogRef.current;
        const asyncResolve = textDialogResolveRef.current;
        textDialogResolveRef.current = null;
        setTextDialog(emptyTextDialog);

        if (asyncResolve) {
            // Promise-based flow: resolve with value, caller handles save
            asyncResolve(value);
            return;
        }
        // Partner-job manual fields never persist locally — route the
        // captured value to the locked change-request dialog instead.
        if (tryRoutePartnerEdit(dialog.field, value)) return;
        // State-based flow: save field directly (existing behavior)
        await updateField({job: j, field: dialog.field, value, isRecurring: j.preBook});
        dialog.onSubmitExtra?.();
        await refreshAndNotify();
    }, [updateField, refreshAndNotify, tryRoutePartnerEdit, jobRef]);

    const handleTextDialogCancel = useCallback(() => {
        const asyncResolve = textDialogResolveRef.current;
        textDialogResolveRef.current = null;
        setTextDialog(emptyTextDialog);
        if (asyncResolve) {
            asyncResolve(null);
        }
    }, []);

    return {
        textDialog,
        openTextDialog,
        openTextDialogAsync,
        handleTextDialogSubmit,
        handleTextDialogCancel,
    };
}
