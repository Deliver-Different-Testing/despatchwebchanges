import {useCallback, useRef, useState} from 'react';
import type {AccessorialChargeDto, JobAccessorialChargeDto, PortionJobInfo, AccessorialChargesDialogProps} from './types';
import type {PricingAnalysisResponse} from '../../../types/ai';
import type {AppliedRowState} from './chargeCalculations';

export type ReasonPrompt = {kind: 'save' | 'delete'; charge: JobAccessorialChargeDto} | {kind: 'add'; charge?: undefined};

export function useAccessorialChargesState(
    job: AccessorialChargesDialogProps['job'],
    showToast: AccessorialChargesDialogProps['showToast'],
) {
    const [availableCharges, setAvailableCharges] = useState<AccessorialChargeDto[]>([]);
    const [appliedCharges, setAppliedCharges] = useState<JobAccessorialChargeDto[]>([]);
    const [appliedRowState, setAppliedRowState] = useState<Record<number, AppliedRowState>>({});
    const [selectedIds, setSelectedIds] = useState<Set<number>>(new Set());
    const [availableInputMap, setAvailableInputMap] = useState<Record<number, string>>({});
    const [availableNotesMap, setAvailableNotesMap] = useState<Record<number, string>>({});
    const [missingInputIds, setMissingInputIds] = useState<Set<number>>(new Set());
    const [isLoadingAvailable, setIsLoadingAvailable] = useState(false);
    const [isLoadingApplied, setIsLoadingApplied] = useState(false);
    const [isAddingCharges, setIsAddingCharges] = useState(false);
    const [isReapplyingRules, setIsReapplyingRules] = useState(false);
    const [reasonPrompt, setReasonPrompt] = useState<ReasonPrompt | null>(null);
    const [reasonText, setReasonText] = useState('');
    const [activePortionJobId, setActivePortionJobId] = useState<number | null>(null);
    const [pricingResult, setPricingResult] = useState<PricingAnalysisResponse | null>(null);

    const initialAppliedChargesRef = useRef<JobAccessorialChargeDto[] | null>(null);

    // Live ucjbAmount fetched from the DB at dialog-open time. More reliable than
    // props.job?.amount, which comes from the AngularJS scope and may not be
    // refreshed after the user deletes/updates charges and re-opens the dialog.
    const liveJobAmountRef = useRef<number | null>(null);

    // We need refs for state that is accessed inside async functions to avoid stale closures.
    const availableChargesRef = useRef(availableCharges);
    availableChargesRef.current = availableCharges;
    const appliedChargesRef = useRef(appliedCharges);
    appliedChargesRef.current = appliedCharges;
    const appliedRowStateRef = useRef(appliedRowState);
    appliedRowStateRef.current = appliedRowState;
    const availableInputMapRef = useRef(availableInputMap);
    availableInputMapRef.current = availableInputMap;
    const availableNotesMapRef = useRef(availableNotesMap);
    availableNotesMapRef.current = availableNotesMap;
    const selectedIdsRef = useRef(selectedIds);
    selectedIdsRef.current = selectedIds;
    const pricingResultRef = useRef(pricingResult);
    pricingResultRef.current = pricingResult;
    const activePortionJobIdRef = useRef(activePortionJobId);
    activePortionJobIdRef.current = activePortionJobId;

    // Keep stable refs for props used in async callbacks
    const jobRef = useRef(job);
    jobRef.current = job;
    const showToastRef = useRef(showToast);
    showToastRef.current = showToast;

    const getActiveJobId = useCallback((): number => {
        const currentJob = jobRef.current;
        const currentActivePortionJobId = activePortionJobIdRef.current;
        return currentActivePortionJobId ?? currentJob?.id ?? 0;
    }, []);

    const getActiveGroupId = useCallback((): number => {
        const currentJob = jobRef.current;
        const currentActivePortionJobId = activePortionJobIdRef.current;
        if (currentActivePortionJobId && currentJob?.portionJobs) {
            const portion = currentJob.portionJobs.find((p: PortionJobInfo) => p.jobId === currentActivePortionJobId);
            if (portion?.accessorialChargeGroupId) return portion.accessorialChargeGroupId;
        }
        return currentJob?.accessorialChargeGroupId ?? 0;
    }, []);

    return {
        availableCharges,
        setAvailableCharges,
        appliedCharges,
        setAppliedCharges,
        appliedRowState,
        setAppliedRowState,
        selectedIds,
        setSelectedIds,
        availableInputMap,
        setAvailableInputMap,
        availableNotesMap,
        setAvailableNotesMap,
        missingInputIds,
        setMissingInputIds,
        isLoadingAvailable,
        setIsLoadingAvailable,
        isLoadingApplied,
        setIsLoadingApplied,
        isAddingCharges,
        setIsAddingCharges,
        isReapplyingRules,
        setIsReapplyingRules,
        reasonPrompt,
        setReasonPrompt,
        reasonText,
        setReasonText,
        activePortionJobId,
        setActivePortionJobId,
        pricingResult,
        setPricingResult,
        initialAppliedChargesRef,
        liveJobAmountRef,
        availableChargesRef,
        appliedChargesRef,
        appliedRowStateRef,
        availableInputMapRef,
        availableNotesMapRef,
        selectedIdsRef,
        pricingResultRef,
        activePortionJobIdRef,
        jobRef,
        showToastRef,
        getActiveJobId,
        getActiveGroupId,
    };
}

export type AccessorialChargesState = ReturnType<typeof useAccessorialChargesState>;
