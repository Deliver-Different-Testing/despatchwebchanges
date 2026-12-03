/**
 * Edit Miles Dialog React Module
 *
 * Opens the dialog that lets staff correct the miles a job is priced on, with a reason.
 */

import React from 'react';

import {EditMilesDialog} from './EditMilesDialog';
import type {DistanceUnit, EditMilesDialogOptions, EditMilesResult} from './types';
import type {ToastService} from '../../../services/toastService';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {createDialogHost} from '../../../utils/reactDialogHost';
import {setManualMiles} from '../../../api/jobDetailApi';

interface EditMilesPayload {
    jobId: number;
    jobNumber: string;
    miles: number;
    isManual: boolean;
    readOnly: boolean;
    unit: DistanceUnit;
}

const host = createDialogHost<EditMilesPayload, EditMilesResult | null>({
    containerId: 'react-edit-miles-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <EditMilesDialog
            open={open}
            jobNumber={payload.jobNumber}
            miles={payload.miles}
            isManual={payload.isManual}
            readOnly={payload.readOnly}
            unit={payload.unit}
            onClose={() => close(null)}
            onSubmit={async (miles, reason) => {
                const {rate, priceLocked} = await setManualMiles(payload.jobId, miles, reason);
                close({miles, rate, priceLocked});
            }}
            showToast={showToast}
        />
    ),
});

export function openEditMilesDialog(options: EditMilesDialogOptions): Promise<EditMilesResult | null> {
    return host.open({
        jobId: options.jobId,
        jobNumber: options.jobNumber,
        miles: options.miles,
        isManual: options.isManual,
        readOnly: options.readOnly ?? false,
        unit: options.unit ?? 'miles',
    });
}

export function setToastService(service: ToastService): void {
    host.setToastService(service);
}

export const reactEditMilesDialog = {
    open: openEditMilesDialog,
    setToastService,
};
