import {useCallback, useEffect} from 'react';
import type {AccessorialChargeDto, JobAccessorialChargeDto} from './types';
import {calculateAmount, type AppliedRowState} from './chargeCalculations';
import type {AccessorialChargesState} from './useAccessorialChargesState';

export function useAccessorialPercentages(state: AccessorialChargesState) {
    const {
        appliedRowState,
        availableChargesRef,
        appliedChargesRef,
        appliedRowStateRef,
        initialAppliedChargesRef,
        liveJobAmountRef,
        setAvailableInputMap,
    } = state;

    const recalculate = useCallback((charge: JobAccessorialChargeDto, row: AppliedRowState): number => {
        const inputValue = row.inputValue !== '' ? parseFloat(row.inputValue) : 0;
        const itemCount = row.itemCount !== '' ? parseInt(row.itemCount, 10) : 1;
        return calculateAmount(charge, inputValue, itemCount);
    }, []);

    const getPercentageCalculationNote = useCallback((charge: AccessorialChargeDto): string | null => {
        if (charge.chargeType !== 'percentage') return null;
        const currentAvailable = availableChargesRef.current;
        if (!currentAvailable.length) return null;
        const orders = currentAvailable.map(c => c.calculationOrder ?? 0);
        const minOrder = Math.min(...orders);
        const maxOrder = Math.max(...orders);
        const currentOrder = charge.calculationOrder ?? 0;
        if (currentOrder === maxOrder && currentOrder !== minOrder) return 'Applied after all other charges';
        if (currentOrder === minOrder && currentOrder !== maxOrder) return 'Applied before all other charges';
        if (currentOrder !== minOrder && currentOrder !== maxOrder) return 'Applied after charges with lower calculation order';
        return null;
    }, [availableChargesRef]);

    // Strips initial pct charge amounts from ucjbAmount so the base reflects freight + non-pct only.
    // Uses liveJobAmount (fetched from DB at open) rather than the stale AngularJS prop.
    const getInitialAdjustedJobAmount = useCallback((): number => {
        const initial = initialAppliedChargesRef.current ?? [];
        const initialPctTotal = initial
            .filter(c => c.chargeType === 'percentage')
            .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);
        return (liveJobAmountRef.current ?? 0) - initialPctTotal;
    }, [initialAppliedChargesRef, liveJobAmountRef]);

    const computePercentageBase = useCallback((
        pctCharge: JobAccessorialChargeDto,
        currentAppliedCharges: JobAccessorialChargeDto[]
    ): number => {
        const initial = initialAppliedChargesRef.current ?? [];
        const initialNonPctTotal = initial
            .filter(c => c.chargeType !== 'percentage' && c.calculationOrder < pctCharge.calculationOrder)
            .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);
        const currentNonPctTotal = currentAppliedCharges
            .filter(c => c.chargeType !== 'percentage' && c.calculationOrder < pctCharge.calculationOrder)
            .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);

        // Use the snapshot inputValue (not the current DB value) as the anchor.
        // Auto-saves update the DB mid-session, so using the current value breaks add/delete symmetry.
        // New charges (not in snapshot) fall back to initialAdjustedJobAmount.
        const initialPctCharge = initial.find(c => c.jobAccessorialChargeId === pctCharge.jobAccessorialChargeId);
        const anchor = initialPctCharge?.inputValue != null
            ? initialPctCharge.inputValue
            : getInitialAdjustedJobAmount();

        return anchor + currentNonPctTotal - initialNonPctTotal;
    }, [getInitialAdjustedJobAmount, initialAppliedChargesRef]);

    const computePercentageInputs = useCallback((
        currentAvailableCharges: AccessorialChargeDto[],
        currentAppliedCharges: JobAccessorialChargeDto[]
    ): void => {
        const initial = initialAppliedChargesRef.current ?? [];

        const inputMap: Record<number, string> = {};
        for (const charge of currentAvailableCharges) {
            if (charge.chargeType !== 'percentage') continue;

            const initialNonPctTotal = initial
                .filter(c => c.chargeType !== 'percentage' && c.calculationOrder < charge.calculationOrder)
                .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);
            const currentNonPctTotal = currentAppliedCharges
                .filter(c => c.chargeType !== 'percentage' && c.calculationOrder < charge.calculationOrder)
                .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);

            inputMap[charge.accessorialChargeId] = String(getInitialAdjustedJobAmount() + currentNonPctTotal - initialNonPctTotal);
        }

        if (Object.keys(inputMap).length === 0) return;
        setAvailableInputMap(prev => ({ ...prev, ...inputMap }));
    }, [getInitialAdjustedJobAmount, initialAppliedChargesRef, setAvailableInputMap]);

    const recomputePercentageInputsFromState = useCallback((): void => {
        const currentAvailable = availableChargesRef.current;
        const currentApplied = appliedChargesRef.current;
        const currentRowState = appliedRowStateRef.current;
        const initial = initialAppliedChargesRef.current ?? [];

        const inputMap: Record<number, string> = {};
        for (const pctCharge of currentAvailable) {
            if (pctCharge.chargeType !== 'percentage') continue;

            const initialNonPctTotal = initial
                .filter(c => c.chargeType !== 'percentage' && c.calculationOrder < pctCharge.calculationOrder)
                .reduce((sum, c) => sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0);

            let currentNonPctTotal = 0;
            let dirtyAdjustment = 0;
            for (const applied of currentApplied) {
                if (applied.chargeType === 'percentage') continue;
                if (applied.calculationOrder >= pctCharge.calculationOrder) continue;

                currentNonPctTotal += applied.overrideAmount ?? applied.calculatedAmount ?? 0;

                const row = currentRowState[applied.jobAccessorialChargeId];
                if (!row?.isDirty) continue;

                const savedAmount = applied.overrideAmount ?? applied.calculatedAmount ?? 0;
                const dirtyAmount = row.overrideAmount !== '' && !isNaN(parseFloat(row.overrideAmount))
                    ? parseFloat(row.overrideAmount)
                    : recalculate(applied, row);
                dirtyAdjustment += dirtyAmount - savedAmount;
            }

            inputMap[pctCharge.accessorialChargeId] = String(getInitialAdjustedJobAmount() + currentNonPctTotal - initialNonPctTotal + dirtyAdjustment);
        }

        if (Object.keys(inputMap).length === 0) return;
        setAvailableInputMap(prev => ({ ...prev, ...inputMap }));
    }, [recalculate, getInitialAdjustedJobAmount, appliedRowStateRef, setAvailableInputMap, initialAppliedChargesRef, availableChargesRef, appliedChargesRef]);

    // Watch appliedRowState for dirty rows and recompute percentage inputs
    useEffect(() => {
        const hasDirtyRows = Object.values(appliedRowState).some(r => r.isDirty);
        if (hasDirtyRows) {
            recomputePercentageInputsFromState();
        }
    }, [appliedRowState, recomputePercentageInputsFromState]);

    return {recalculate, getPercentageCalculationNote, computePercentageBase, computePercentageInputs};
}
