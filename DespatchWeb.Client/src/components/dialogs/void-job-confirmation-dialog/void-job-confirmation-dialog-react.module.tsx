/**
 * Void Job Confirmation Dialog React Module
 *
 * Entry point for the React-based Void Job Confirmation Dialog.
 */

import React from 'react';
import {VoidJobConfirmationDialog, type VoidJobDialogJob, type VoidJobResult, type RelatedJob} from './VoidJobConfirmationDialog';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {jobApi} from '../../../api/jobApi';
import type {ToastService} from '../../../services/toastService';
import {createDialogHost} from '../../../utils/reactDialogHost';

async function loadRelatedJobs(jobId: number, isArchived: boolean, isBulkJob: boolean): Promise<RelatedJob[]> {
    const results = await jobApi.getRelatedJobsMultiSelectList(jobId, isArchived, isBulkJob);
    return results.map(r => ({
        id: r.id,
        text: r.text,
        selected: r.selected,
        isBulkJob: r.isBulkJob,
        isArchived: r.isArchived,
    }));
}

const host = createDialogHost<{job: VoidJobDialogJob}, VoidJobResult | null>({
    containerId: 'react-void-job-confirmation-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <VoidJobConfirmationDialog
            open={open}
            job={payload.job}
            onClose={() => close(null)}
            onConfirm={close}
            onLoadRelatedJobs={loadRelatedJobs}
            onVoidJob={(jobId, voidSingleJobOnly, voidReason, selectedJobIds, selectedBulkJobIds) =>
                jobApi.voidJob({jobId, voidSingleJobOnly, voidReason, selectedJobIds, selectedBulkJobIds})}
            onVoidBulkJob={(bulkJobId, voidSingleJobOnly, voidReason, selectedJobIds) =>
                jobApi.voidBulkJob({bulkJobId, voidSingleJobOnly, voidReason, selectedJobIds})}
            showToast={showToast}
        />
    ),
});

export function openVoidJobConfirmationDialog(
    job: VoidJobDialogJob,
    toastService?: ToastService
): Promise<VoidJobResult | null> {
    return host.open({job}, toastService);
}

export const reactVoidJobConfirmationDialog = {
    open: openVoidJobConfirmationDialog,
};
