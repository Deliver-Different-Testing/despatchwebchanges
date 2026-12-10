import {useCallback, useEffect, useEffectEvent, useRef} from 'react';
import {accessorialChargesApi} from '../../../api/accessorialChargesApi';
import {errorMessageOf} from '../../../utils/errorMessage';
import type {AccessorialChargeDto, JobAccessorialChargeDto, AccessorialChargesDialogProps} from './types';
import type {AppliedRowState} from './chargeCalculations';
import type {AccessorialChargesState} from './useAccessorialChargesState';
import type {useAccessorialPercentages} from './useAccessorialPercentages';

export function useAccessorialChargesLoader(
    state: AccessorialChargesState,
    percentages: ReturnType<typeof useAccessorialPercentages>,
    open: boolean,
    job: AccessorialChargesDialogProps['job'],
) {
    const {
        setAvailableCharges,
        setAppliedCharges,
        setAppliedRowState,
        setSelectedIds,
        setAvailableInputMap,
        setAvailableNotesMap,
        setMissingInputIds,
        setIsLoadingAvailable,
        setIsLoadingApplied,
        setIsAddingCharges,
        setActivePortionJobId,
        activePortionJobId,
        activePortionJobIdRef,
        initialAppliedChargesRef,
        liveJobAmountRef,
        jobRef,
        showToastRef,
        getActiveJobId,
        getActiveGroupId,
    } = state;

    const {computePercentageBase, computePercentageInputs} = percentages;

    const loadAppliedCharges = useCallback(async (): Promise<JobAccessorialChargeDto[] | null> => {
        const activeJobId = getActiveJobId();
        if (!activeJobId) return null;

        setIsLoadingApplied(true);
        try {
            const charges = await accessorialChargesApi.getAppliedCharges(activeJobId);
            const rowState: Record<number, AppliedRowState> = {};
            for (const c of charges) {
                rowState[c.jobAccessorialChargeId] = {
                    inputValue: c.inputValue != null ? String(c.inputValue) : '',
                    itemCount: String(c.itemCount ?? 1),
                    notes: c.notes ?? '',
                    overrideAmount: c.overrideAmount != null ? String(c.overrideAmount) : '',
                    driverOverrideAmount: c.driverOverrideAmount != null ? String(c.driverOverrideAmount) : '',
                    isDirty: false,
                    isSaving: false,
                    isDeleting: false,
                };
            }
            if (initialAppliedChargesRef.current === null) {
                initialAppliedChargesRef.current = charges;
            }
            setAppliedCharges(charges);
            setAppliedRowState(rowState);
            setIsLoadingApplied(false);
            return charges;
        } catch (error: unknown) {
            showToastRef.current(`Couldn't load applied charges. ${errorMessageOf(error, 'Try again.')}`, 'error');
            setIsLoadingApplied(false);
            return null;
        }
    }, [getActiveJobId, showToastRef, initialAppliedChargesRef, setIsLoadingApplied, setAppliedCharges, setAppliedRowState]);

    const loadAvailableCharges = useCallback(async (): Promise<AccessorialChargeDto[] | null> => {
        const currentJob = jobRef.current;
        const activeJobId = getActiveJobId();
        const activeGroupId = getActiveGroupId();
        if (!activeJobId || !activeGroupId) return null;

        setIsLoadingAvailable(true);
        try {
            const charges = await accessorialChargesApi.getAvailableCharges(
                activeGroupId,
                activeJobId
            );
            const autoInputMap: Record<number, string> = {};
            for (const c of charges) {
                if (c.minimumQuantity != null) {
                    autoInputMap[c.accessorialChargeId] = String(c.minimumQuantity);
                }
                if (c.unitTypeName === 'Pounds' || c.unitTypeName === 'Kilograms') {
                    if (currentJob?.weight != null) autoInputMap[c.accessorialChargeId] = String(currentJob.weight);
                } else if (c.unitTypeName === 'Quantity') {
                    if (currentJob?.quantity != null) autoInputMap[c.accessorialChargeId] = String(currentJob.quantity);
                }
            }
            setAvailableCharges(charges);
            setAvailableInputMap(prev => ({ ...autoInputMap, ...prev }));
            setIsLoadingAvailable(false);
            return charges;
        } catch (error: unknown) {
            showToastRef.current(`Couldn't load available charges. ${errorMessageOf(error, 'Try again.')}`, 'error');
            setIsLoadingAvailable(false);
            return null;
        }
    }, [getActiveJobId, getActiveGroupId, setAvailableInputMap, setAvailableCharges, showToastRef, jobRef, setIsLoadingAvailable]);

    const loadAll = useCallback(async (): Promise<JobAccessorialChargeDto[]> => {
        const activeJobId = getActiveJobId();
        const [available, applied, liveAmount] = await Promise.all([
            loadAvailableCharges(),
            loadAppliedCharges(),
            activeJobId ? accessorialChargesApi.getJobAmount(activeJobId).catch(() => null) : Promise.resolve(null),
        ]);
        // Only set once per session (same principle as initialAppliedCharges).
        // Mid-session adds/delete update ucjbAmount via triggers, but the delta-based
        // calculation in initialAdjustedJobAmount relies on the value being stable.
        if (liveJobAmountRef.current === null && liveAmount !== null) liveJobAmountRef.current = liveAmount;
        computePercentageInputs(available ?? [], applied ?? []);
        return applied ?? [];
    }, [getActiveJobId, loadAvailableCharges, loadAppliedCharges, computePercentageInputs, liveJobAmountRef]);

    const autoSavePercentageCharges = useCallback(async (currentAppliedCharges: JobAccessorialChargeDto[]): Promise<void> => {
        const percentageCharges = currentAppliedCharges.filter(
            c => c.chargeType === 'percentage' && c.overrideAmount == null
        );
        if (percentageCharges.length === 0) return;

        let didSave = false;
        for (const charge of percentageCharges) {
            const newBase = computePercentageBase(charge, currentAppliedCharges);
            if (Math.abs(newBase - (charge.inputValue ?? 0)) < 0.01) continue;

            try {
                await accessorialChargesApi.updateCharge(charge.jobAccessorialChargeId, {
                    inputValue: newBase,
                    itemCount: charge.itemCount,
                    notes: charge.notes || undefined,
                    overrideAmount: undefined,
                    driverOverrideAmount: charge.driverOverrideAmount,
                });
                didSave = true;
            } catch (error: unknown) {
                showToastRef.current(`Couldn't update percentage charge "${charge.name}". ${errorMessageOf(error, 'Try again.')}`, 'error');
            }
        }

        if (didSave) {
            await loadAppliedCharges();
        }
    }, [computePercentageBase, loadAppliedCharges, showToastRef]);

    // ── Reset helper ──────────────────────────────────────────────────────────

    const clearLoadedState = useCallback(() => {
        initialAppliedChargesRef.current = null;
        liveJobAmountRef.current = null;
        setAvailableCharges([]);
        setAppliedCharges([]);
        setAppliedRowState({});
        setSelectedIds(new Set());
        setAvailableInputMap({});
        setAvailableNotesMap({});
        setMissingInputIds(new Set());
        setIsLoadingAvailable(false);
        setIsLoadingApplied(false);
        setIsAddingCharges(false);
    }, [liveJobAmountRef, setSelectedIds, setAppliedRowState, setIsAddingCharges, setAvailableCharges, initialAppliedChargesRef, setIsLoadingApplied, setAppliedCharges, setMissingInputIds, setAvailableNotesMap, setAvailableInputMap, setIsLoadingAvailable]);

    const resetAndLoad = useCallback((portionJobId: number | null) => {
        clearLoadedState();
        setActivePortionJobId(portionJobId);
        // Sync the ref immediately - getActiveJobId/getActiveGroupId read this ref, and it
        // otherwise only updates on the next render (too late for a load call issued right
        // after resetAndLoad, e.g. on mount or refresh, which would resolve the wrong job).
        activePortionJobIdRef.current = portionJobId;
    }, [clearLoadedState, activePortionJobIdRef, setActivePortionJobId]);

    // We need a ref to loadAll so the effect can call it after state resets
    const loadAllRef = useRef(loadAll);
    loadAllRef.current = loadAll;

    // Track whether we need to trigger a load after resetting
    const pendingLoadRef = useRef(false);

    // ── Effects ───────────────────────────────────────────────────────────────

    // Dialog open effect
    const prevOpenRef = useRef(open);
    useEffect(() => {
        const justOpened = open && !prevOpenRef.current;
        prevOpenRef.current = open;

        if (justOpened || (open && prevOpenRef.current)) {
            if (justOpened) {
                const firstPortionJobId = job?.portionJobs?.[0]?.jobId ?? null;
                resetAndLoad(firstPortionJobId);
                pendingLoadRef.current = true;
            }
        }
    }, [open, job, resetAndLoad]);

    // ComponentDidMount equivalent: if open on first render
    const didMountRef = useRef(false);
    const loadIfOpenOnMount = useEffectEvent(() => {
        if (!didMountRef.current) {
            didMountRef.current = true;
            if (open) {
                const firstPortionJobId = job?.portionJobs?.[0]?.jobId ?? null;
                resetAndLoad(firstPortionJobId);
                pendingLoadRef.current = true;
            }
        }
    });
    useEffect(() => {
        loadIfOpenOnMount();
    }, []);

    // Execute pending load after state resets settle
    useEffect(() => {
        if (pendingLoadRef.current) {
            pendingLoadRef.current = false;
            void loadAllRef.current();
        }
    }, [activePortionJobId]);

    return {loadAllRef, pendingLoadRef, autoSavePercentageCharges, clearLoadedState, resetAndLoad};
}
