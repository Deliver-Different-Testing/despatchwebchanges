import {useCallback} from 'react';
import {accessorialChargesApi} from '../../../api/accessorialChargesApi';
import {analyzePricing, recordPricingOutcome} from '../../../api/aiAssistantApi';
import {useAiDraft} from '../../../hooks/useAiDraft';
import {errorMessageOf} from '../../../utils/errorMessage';
import {isReasonValid} from '../shared/mantine';
import type {usePricingReasonMode} from '../../../hooks/usePricingReasonMode';
import type {JobAccessorialChargeCreateRequest, JobAccessorialChargeDto, JobAccessorialChargeUpdateRequest} from './types';
import {isAutoPopulated, patchRow, type AppliedRowState} from './chargeCalculations';
import type {AccessorialChargesState} from './useAccessorialChargesState';
import type {useAccessorialChargesLoader} from './useAccessorialChargesLoader';

export function useAccessorialChargeActions(
    state: AccessorialChargesState,
    loader: ReturnType<typeof useAccessorialChargesLoader>,
    reasonMode: ReturnType<typeof usePricingReasonMode>,
) {
    const {
        setAppliedCharges,
        setAppliedRowState,
        setSelectedIds,
        setAvailableInputMap,
        setAvailableNotesMap,
        setMissingInputIds,
        setIsAddingCharges,
        setIsReapplyingRules,
        setReasonPrompt,
        reasonPrompt,
        reasonText,
        setReasonText,
        setPricingResult,
        setActivePortionJobId,
        activePortionJobIdRef,
        availableChargesRef,
        appliedRowStateRef,
        availableInputMapRef,
        availableNotesMapRef,
        selectedIdsRef,
        pricingResultRef,
        showToastRef,
        getActiveJobId,
        getActiveGroupId,
    } = state;

    const {loadAllRef, pendingLoadRef, autoSavePercentageCharges, clearLoadedState, resetAndLoad} = loader;

    const {runDraft: runSuggest, isDrafting: isSuggesting} = useAiDraft();

    const handlePortionTabClick = useCallback((jobId: number): void => {
        if (jobId === activePortionJobIdRef.current) return;
        clearLoadedState();
        setActivePortionJobId(jobId);
        pendingLoadRef.current = true;
    }, [clearLoadedState, setActivePortionJobId, activePortionJobIdRef, pendingLoadRef]);

    const handleRefresh = useCallback((): void => {
        // Reload the same portion (or main job) that's already active, so
        // activePortionJobId doesn't change - the pendingLoadRef/effect combo
        // only fires on an actual state change, so we call the loader directly
        // instead of relying on that side channel.
        resetAndLoad(activePortionJobIdRef.current);
        void loadAllRef.current();
    }, [resetAndLoad, activePortionJobIdRef, loadAllRef]);

    // Ask Auto-Mate for a re-rate anomaly + suggested charges, then pre-select the
    // suggested charges in the Add table so the operator reviews and confirms via
    // the existing "Add Selected Charges" flow (nothing is applied automatically).
    const handleSuggestCharges = useCallback(async (): Promise<void> => {
        const activeJobId = getActiveJobId();
        const activeGroupId = getActiveGroupId();
        if (!activeJobId || !activeGroupId) return;

        const result = await runSuggest((signal) => analyzePricing(activeJobId, activeGroupId, {signal}));
        if (!result) return;
        setPricingResult(result);

        const available = availableChargesRef.current;
        const applyIds = new Set<number>();
        const inputs: Record<number, string> = {};
        for (const s of result.suggestions) {
            const charge = available.find(c => c.accessorialChargeId === s.accessorialChargeId && !c.alreadyApplied);
            if (!charge) continue;
            applyIds.add(s.accessorialChargeId);
            if (s.suggestedInputValue != null) inputs[s.accessorialChargeId] = String(s.suggestedInputValue);
        }
        if (applyIds.size > 0) {
            setSelectedIds(prev => new Set([...prev, ...applyIds]));
            setAvailableInputMap(prev => ({...prev, ...inputs}));
        }
    }, [getActiveJobId, getActiveGroupId, runSuggest, setAvailableInputMap, setSelectedIds, availableChargesRef, setPricingResult]);

    // ── Applied row handlers ──────────────────────────────────────────────────

    const setRowField = useCallback((id: number, field: keyof AppliedRowState, value: AppliedRowState[keyof AppliedRowState]): void => {
        setAppliedRowState(prev => patchRow(prev, id, {[field]: value, isDirty: true}));
    }, [setAppliedRowState]);

    const handleSaveRow = useCallback(async (charge: JobAccessorialChargeDto, reason?: string): Promise<void> => {
        const row = appliedRowStateRef.current[charge.jobAccessorialChargeId];
        if (!row) return;

        const inputValue = row.inputValue !== '' ? parseFloat(row.inputValue) : undefined;
        const itemCount = row.itemCount !== '' ? parseInt(row.itemCount, 10) : 1;

        const overrideAmount = row.overrideAmount !== '' ? parseFloat(row.overrideAmount) : undefined;
        const driverOverrideAmount = row.driverOverrideAmount !== '' ? parseFloat(row.driverOverrideAmount) : undefined;
        const request: JobAccessorialChargeUpdateRequest = {
            inputValue: isNaN(inputValue as number) ? undefined : inputValue,
            itemCount: isNaN(itemCount) ? 1 : itemCount,
            notes: row.notes || undefined,
            overrideAmount: overrideAmount !== undefined && !isNaN(overrideAmount) ? overrideAmount : undefined,
            driverOverrideAmount: driverOverrideAmount !== undefined && !isNaN(driverOverrideAmount) ? driverOverrideAmount : undefined,
            reason,
        };

        setAppliedRowState(prev => patchRow(prev, charge.jobAccessorialChargeId, {isSaving: true}));

        try {
            const updated = await accessorialChargesApi.updateCharge(charge.jobAccessorialChargeId, request);
            setAppliedCharges(prev =>
                prev.map(c =>
                    c.jobAccessorialChargeId === charge.jobAccessorialChargeId ? updated : c
                )
            );
            setAppliedRowState(prev => ({
                ...prev,
                [charge.jobAccessorialChargeId]: {
                    inputValue: updated.inputValue != null ? String(updated.inputValue) : '',
                    itemCount: String(updated.itemCount ?? 1),
                    notes: updated.notes ?? '',
                    overrideAmount: updated.overrideAmount != null ? String(updated.overrideAmount) : '',
                    driverOverrideAmount: updated.driverOverrideAmount != null ? String(updated.driverOverrideAmount) : '',
                    isDirty: false,
                    isSaving: false,
                    isDeleting: false,
                },
            }));
            showToastRef.current(`Charge "${charge.name}" updated`, 'success');
            const applied = await loadAllRef.current();
            if (charge.chargeType !== 'percentage') await autoSavePercentageCharges(applied);
        } catch (error: unknown) {
            showToastRef.current(`Couldn't save charge. ${errorMessageOf(error, 'Try again.')}`, 'error');
            setAppliedRowState(prev => patchRow(prev, charge.jobAccessorialChargeId, {isSaving: false}));
        }
    }, [autoSavePercentageCharges, showToastRef, loadAllRef, setAppliedRowState, setAppliedCharges, appliedRowStateRef]);

    const handleReapplyRules = useCallback(async (): Promise<void> => {
        setIsReapplyingRules(true);
        try {
            await accessorialChargesApi.reapplyRules(getActiveJobId());
            const applied = await loadAllRef.current();
            await autoSavePercentageCharges(applied);
            showToastRef.current('Rules re-applied', 'success');
        } catch (error: unknown) {
            showToastRef.current(`Couldn't re-apply rules. ${errorMessageOf(error, 'Try again.')}`, 'error');
        } finally {
            setIsReapplyingRules(false);
        }
    }, [autoSavePercentageCharges, getActiveJobId, setIsReapplyingRules, loadAllRef, showToastRef]);

    const handleDeleteRow = useCallback(async (charge: JobAccessorialChargeDto, reason: string): Promise<void> => {
        if (charge.alwaysApply) return; // locked - always included on this rate

        setAppliedRowState(prev => patchRow(prev, charge.jobAccessorialChargeId, {isDeleting: true}));

        try {
            await accessorialChargesApi.deleteCharge(charge.jobAccessorialChargeId, reason);
            setAppliedCharges(prev =>
                prev.filter(c => c.jobAccessorialChargeId !== charge.jobAccessorialChargeId)
            );
            setAppliedRowState(prev => {
                const updated = { ...prev };
                delete updated[charge.jobAccessorialChargeId];
                return updated;
            });
            showToastRef.current(
                charge.appliedByRule
                    ? `Charge "${charge.name}" removed. It won't be added again automatically.`
                    : `Charge "${charge.name}" removed`,
                'success');
            const applied = await loadAllRef.current();
            await autoSavePercentageCharges(applied);
        } catch (error: unknown) {
            showToastRef.current(`Couldn't delete charge. ${errorMessageOf(error, 'Try again.')}`, 'error');
            setAppliedRowState(prev => patchRow(prev, charge.jobAccessorialChargeId, {isDeleting: false}));
        }
    }, [autoSavePercentageCharges, setAppliedRowState, loadAllRef, setAppliedCharges, showToastRef]);

    const requestSaveRow = useCallback((charge: JobAccessorialChargeDto): void => {
        const row = appliedRowStateRef.current[charge.jobAccessorialChargeId];
        if (!row) return;
        const parse = (value: string): number | undefined => {
            const parsed = value !== '' ? parseFloat(value) : undefined;
            return parsed !== undefined && !isNaN(parsed) ? parsed : undefined;
        };
        const overridesChanged = parse(row.overrideAmount) !== (charge.overrideAmount ?? undefined)
            || parse(row.driverOverrideAmount) !== (charge.driverOverrideAmount ?? undefined);
        if (overridesChanged) {
            setReasonText('');
            setReasonPrompt({kind: 'save', charge});
        } else {
            void handleSaveRow(charge);
        }
    }, [handleSaveRow, setReasonPrompt, setReasonText, appliedRowStateRef]);

    const requestDeleteRow = useCallback((charge: JobAccessorialChargeDto): void => {
        if (charge.alwaysApply) return;
        setReasonText('');
        setReasonPrompt({kind: 'delete', charge});
    }, [setReasonText, setReasonPrompt]);

    // ── Add charges handlers ──────────────────────────────────────────────────

    const handleToggleAvailable = useCallback((chargeId: number): void => {
        setSelectedIds(prev => {
            const next = new Set(prev);
            if (next.has(chargeId)) next.delete(chargeId);
            else next.add(chargeId);
            return next;
        });
    }, [setSelectedIds]);

    const handleAvailableNoteChange = useCallback((chargeId: number, value: string): void => {
        setAvailableNotesMap(prev => ({ ...prev, [chargeId]: value }));
    }, [setAvailableNotesMap]);

    const handleAppliedInputBlur = useCallback((jobAccessorialChargeId: number, minimumQuantity: number | undefined): void => {
        if (!minimumQuantity) return;
        const row = appliedRowStateRef.current[jobAccessorialChargeId];
        if (!row) return;
        const val = parseFloat(row.inputValue ?? '');
        if (!isNaN(val) && val < minimumQuantity) {
            setRowField(jobAccessorialChargeId, 'inputValue', String(minimumQuantity));
        }
    }, [setRowField, appliedRowStateRef]);

    const handleAvailableInputBlur = useCallback((chargeId: number): void => {
        const currentAvailable = availableChargesRef.current;
        const currentInputMap = availableInputMapRef.current;
        const charge = currentAvailable.find(c => c.accessorialChargeId === chargeId);
        if (!charge?.minimumQuantity) return;
        const val = parseFloat(currentInputMap[chargeId] ?? '');
        if (!isNaN(val) && val < charge.minimumQuantity) {
            setAvailableInputMap(prev => ({ ...prev, [chargeId]: String(charge.minimumQuantity) }));
        }
    }, [setAvailableInputMap, availableChargesRef, availableInputMapRef]);

    const handleAvailableInputChange = useCallback((chargeId: number, value: string): void => {
        setMissingInputIds(prev => {
            const next = new Set(prev);
            next.delete(chargeId);
            return next;
        });
        setAvailableInputMap(prev => ({ ...prev, [chargeId]: value }));
    }, [setMissingInputIds, setAvailableInputMap]);

    const handleAddSelected = useCallback(async (reason?: string): Promise<void> => {
        const currentAvailable = availableChargesRef.current;
        const currentSelectedIds = selectedIdsRef.current;
        const currentInputMap = availableInputMapRef.current;
        const currentNotesMap = availableNotesMapRef.current;
        const activeJobId = getActiveJobId();
        if (!activeJobId || currentSelectedIds.size === 0) return;

        const selectedCharges = currentAvailable.filter(c => currentSelectedIds.has(c.accessorialChargeId));

        const missing = selectedCharges.filter(c => {
            if (c.chargeType === 'flat' || isAutoPopulated(c)) return false;
            const raw = currentInputMap[c.accessorialChargeId];
            return raw === undefined || raw === '' || isNaN(parseFloat(raw));
        });
        if (missing.length > 0) {
            setMissingInputIds(new Set(missing.map(c => c.accessorialChargeId)));
            return;
        }

        if (reason === undefined) {
            setReasonText('');
            setReasonPrompt({kind: 'add'});
            return;
        }

        const toAdd: JobAccessorialChargeCreateRequest[] = selectedCharges
            .sort((a, b) => a.calculationOrder - b.calculationOrder)
            .map(c => {
                const raw = currentInputMap[c.accessorialChargeId];
                const parsed = raw !== undefined && raw !== '' ? parseFloat(raw) : NaN;
                return {
                    accessorialChargeId: c.accessorialChargeId,
                    inputValue: !isNaN(parsed) ? parsed : undefined,
                    itemCount: 1,
                    notes: currentNotesMap[c.accessorialChargeId] || undefined,
                    reason,
                };
            });

        setIsAddingCharges(true);
        try {
            await accessorialChargesApi.addCharges(activeJobId, toAdd);
            const lastPricingResult = pricingResultRef.current;
            const suggestedIds = lastPricingResult?.suggestions.map(s => s.accessorialChargeId) ?? [];
            if (suggestedIds.length > 0) {
                // Audit trail only; never let it block or fail the add.
                void recordPricingOutcome({
                    jobId: activeJobId,
                    suggestedChargeIds: suggestedIds,
                    acceptedChargeIds: toAdd.map(c => c.accessorialChargeId).filter(id => suggestedIds.includes(id)),
                }).catch(() => undefined);
            }
            setSelectedIds(new Set());
            setAvailableInputMap({});
            setAvailableNotesMap({});
            setIsAddingCharges(false);
            showToastRef.current(`${toAdd.length} charge${toAdd.length === 1 ? "" : "s"} added`, 'success');
            const applied = await loadAllRef.current();
            await autoSavePercentageCharges(applied);
        } catch (error: unknown) {
            showToastRef.current(`Couldn't add charges. ${errorMessageOf(error, 'Try again.')}`, 'error');
            setIsAddingCharges(false);
        }
    }, [pricingResultRef, getActiveJobId, autoSavePercentageCharges, setAvailableInputMap, availableNotesMapRef, setReasonText, availableInputMapRef, showToastRef, setAvailableNotesMap, setReasonPrompt, setSelectedIds, loadAllRef, setMissingInputIds, setIsAddingCharges, selectedIdsRef, availableChargesRef]);

    const confirmReasonPrompt = useCallback((): void => {
        if (!reasonPrompt || !isReasonValid(reasonText, reasonMode)) return;
        const reason = reasonText.trim();
        setReasonPrompt(null);
        if (reasonPrompt.kind === 'add') void handleAddSelected(reason);
        else if (reasonPrompt.kind === 'save') void handleSaveRow(reasonPrompt.charge, reason);
        else void handleDeleteRow(reasonPrompt.charge, reason);
    }, [reasonPrompt, reasonText, handleAddSelected, handleSaveRow, handleDeleteRow, reasonMode, setReasonPrompt]);

    return {
        isSuggesting,
        handlePortionTabClick,
        handleRefresh,
        handleSuggestCharges,
        setRowField,
        handleAppliedInputBlur,
        requestSaveRow,
        requestDeleteRow,
        handleReapplyRules,
        handleToggleAvailable,
        handleAvailableNoteChange,
        handleAvailableInputBlur,
        handleAvailableInputChange,
        handleAddSelected,
        confirmReasonPrompt,
    };
}
