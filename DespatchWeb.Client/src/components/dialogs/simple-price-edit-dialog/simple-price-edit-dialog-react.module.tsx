/**
 * Simple Price Edit Dialog React Module
 *
 * Entry point for the React-based Simple Price Edit Dialog.
 * Exposes global functions to open the dialog from AngularJS.
 */

import React from 'react';

import { SimplePriceEditDialog } from './SimplePriceEditDialog';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import { type PriceEditResult, type PricingMode, type SimplePriceEditDialogOptions, type ChildJobPrice, type ChildPriceUpdate } from './types';
import type { IJobGroupDto } from '../../../types/interfaces/job.interface';
import { apiClient } from '../../../api/client';
import type { ToastService } from '../../../services/toastService';
import {createDialogHost} from '../../../utils/reactDialogHost';

interface SimplePriceEditPayload {
    jobId: number;
    jobNumber: string;
    currentCharge: number;
    isPrebook: boolean;
    isBulk: boolean;
    hideRecalculate?: boolean;
    childJobs: ChildJobPrice[];
    readOnly: boolean;
    /** Set once a save succeeds, so closing afterwards reports what was saved. */
    saved?: PriceEditResult;
}

// --- API helpers ---

async function applyRecalculatedJobRate(jobId: number, isPrebook: boolean): Promise<number> {
    const result = await apiClient.post<{ rate: number }>('job/ApplyRecalculatedJobRate', null, {
        params: { jobId, isPrebook },
    });
    return result.rate;
}

async function getJobGroup(jobId: number): Promise<IJobGroupDto> {
    return apiClient.get<IJobGroupDto>('job/Detail', { jobId });
}

async function repriceJobWithBaseAmount(jobId: number, isPrebook: boolean, baseAmount: number, reason: string): Promise<number> {
    return apiClient.post<number>('job/RepriceJobWithBaseAmount', { jobId, isPrebook, baseAmount, reason });
}

async function simpleRepriceJobManual(jobId: number, isPrebook: boolean, isBulk: boolean, newPrice: number, reason: string): Promise<void> {
    await apiClient.post('job/SimpleRepriceJobManual', { jobId, isPrebook, isBulk, newPrice, reason });
}

async function loadChildJobs(jobId: number): Promise<ChildJobPrice[]> {
    try {
        const group = await getJobGroup(jobId);
        return group.relatedJobs
            .filter(j => j.rootParentId !== undefined && j.rootParentId === jobId)
            .map(j => ({
                jobId: j.id,
                jobNumber: j.jobNo,
                charge: j.charge,
                isPrebook: j.preBook,
                isBulkJob: j.isBulkJob,
            }));
    } catch {
        // Non-fatal — proceed without child jobs
        return [];
    }
}

async function save(
    payload: SimplePriceEditPayload,
    mode: PricingMode,
    amount: number,
    childUpdates: ChildPriceUpdate[],
    reason: string,
): Promise<number> {
    const { jobId, isPrebook, isBulk } = payload;
    let savedAmount = 0;

    if (mode === 'recalculate') {
        savedAmount = await applyRecalculatedJobRate(jobId, isPrebook);
    } else if (mode === 'base') {
        savedAmount = await repriceJobWithBaseAmount(jobId, isPrebook, amount, reason);
    } else if (mode === 'gross') {
        await simpleRepriceJobManual(jobId, isPrebook, isBulk, amount, reason);
        savedAmount = amount;
    }

    // Recorded before the child saves: if one of those fails the parent's new price is still
    // committed, and closing must report it so the caller refreshes.
    host.update(state => ({...state, saved: {mode, amount: savedAmount}}));

    await Promise.all(
        childUpdates.map(c => simpleRepriceJobManual(c.jobId, c.isPrebook, c.isBulkJob, c.newPrice, reason))
    );

    return savedAmount;
}

const host = createDialogHost<SimplePriceEditPayload, PriceEditResult | null>({
    containerId: 'react-simple-price-edit-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <SimplePriceEditDialog
            open={open}
            jobNumber={payload.jobNumber}
            currentCharge={payload.currentCharge}
            isPrebook={payload.isPrebook}
            isBulk={payload.isBulk}
            hideRecalculate={payload.hideRecalculate}
            childJobs={payload.childJobs}
            readOnly={payload.readOnly}
            onClose={() => close(payload.saved ?? null)}
            onSubmit={(mode, amount, childUpdates, reason) => save(payload, mode, amount, childUpdates, reason)}
            showToast={showToast}
        />
    ),
});

export async function openSimplePriceEditDialog(options: SimplePriceEditDialogOptions): Promise<PriceEditResult | null> {
    // Fetch child jobs before showing — non-fatal if unavailable
    const childJobs = await loadChildJobs(options.jobId);

    return host.open({
        jobId: options.jobId,
        jobNumber: options.jobNumber,
        currentCharge: options.currentCharge,
        isPrebook: options.isPrebook,
        isBulk: options.isBulk ?? false,
        hideRecalculate: options.hideRecalculate,
        childJobs,
        readOnly: options.readOnly ?? false,
    });
}

export function setToastService(service: ToastService): void {
    host.setToastService(service);
}

export const reactSimplePriceEditDialog = {
    open: openSimplePriceEditDialog,
    setToastService,
};
