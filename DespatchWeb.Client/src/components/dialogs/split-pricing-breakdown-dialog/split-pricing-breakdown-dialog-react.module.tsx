/**
 * Split Pricing Breakdown Dialog React Module
 *
 * Entry point for the React-based Split Pricing Breakdown Dialog.
 */

import React from 'react';
import {SplitPricingBreakdownDialog} from './SplitPricingBreakdownDialog';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {pricingBreakdownApi} from '../../../api/pricingBreakdownApi';
import {splitPriceBreakdownApi} from '../../../api/splitPriceBreakdownApi';
import type {ToastService} from '../../../services/toastService';
import {createDialogHost} from '../../../utils/reactDialogHost';
import type {SplitPriceBreakdown, UpdateSplitPricingBreakdownRequest} from '../../../types/splitJobs';

interface ApiService {
    save: (request: UpdateSplitPricingBreakdownRequest) => Promise<void>;
    addItem: (jobId: number, name: string, revenue: number, isArchived: boolean, reason: string) => Promise<SplitPriceBreakdown>;
    deleteItem: (jobId: number, pricingBreakdownId: number, isArchived: boolean, reason: string) => Promise<SplitPriceBreakdown>;
}

interface SplitPricingBreakdownPayload {
    breakdown: SplitPriceBreakdown;
    apiService: ApiService;
    readOnly?: boolean;
    highlightLegId?: number;
}

async function refetchOrThrow(jobId: number, isArchived: boolean): Promise<SplitPriceBreakdown> {
    const refreshed = await splitPriceBreakdownApi.getSplitPricingBreakdown(jobId, isArchived);
    if (!refreshed) {
        throw new Error('This job is no longer a split parent with an editable breakdown.');
    }
    return refreshed;
}

const host = createDialogHost<SplitPricingBreakdownPayload, null>({
    containerId: 'react-split-pricing-breakdown-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <SplitPricingBreakdownDialog
            mode="edit"
            open={open}
            breakdown={payload.breakdown}
            onClose={() => close(null)}
            onSave={(request) => payload.apiService.save(request)}
            onAddItem={(name, revenue, reason) => payload.apiService.addItem(
                payload.breakdown.jobId, name, revenue, payload.breakdown.isArchived ?? false, reason)}
            onDeleteItem={(pricingBreakdownId, reason) => payload.apiService.deleteItem(
                payload.breakdown.jobId, pricingBreakdownId, payload.breakdown.isArchived ?? false, reason)}
            showToast={showToast}
            readOnly={payload.readOnly}
            highlightLegId={payload.highlightLegId}
        />
    ),
});

export function setToastService(service: ToastService): void {
    host.setToastService(service);
}

function createDefaultApiService(): ApiService {
    return {
        save: (request) => splitPriceBreakdownApi.updateSplitPricingBreakdown(request),
        addItem: async (jobId, name, revenue, isArchived, reason) => {
            await pricingBreakdownApi.addPriceBreakdown({name, amount: revenue, childJobId: jobId, isArchived, reason});
            return refetchOrThrow(jobId, isArchived);
        },
        deleteItem: async (jobId, pricingBreakdownId, isArchived, reason) => {
            await pricingBreakdownApi.deletePriceBreakdown({chargeId: pricingBreakdownId, jobId, isArchived, reason});
            return refetchOrThrow(jobId, isArchived);
        },
    };
}

export function openSplitPricingBreakdownDialog(
    breakdown: SplitPriceBreakdown,
    options?: {readOnly?: boolean; highlightLegId?: number},
    apiService?: ApiService,
): Promise<null> {
    return host.open({
        breakdown,
        apiService: apiService ?? createDefaultApiService(),
        readOnly: options?.readOnly,
        highlightLegId: options?.highlightLegId,
    });
}

export const reactSplitPricingBreakdownDialog = {
    open: openSplitPricingBreakdownDialog,
    setToastService,
};
