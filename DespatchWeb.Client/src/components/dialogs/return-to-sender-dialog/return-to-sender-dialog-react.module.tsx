/**
 * Return to sender dialog module: opens the dialog from a job and resolves with the booked return, or null.
 */

import React from 'react';
import {ReturnToSenderDialog} from './ReturnToSenderDialog';
import type {ToastService} from '../../../services/toastService';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {createDialogHost} from '../../../utils/reactDialogHost';
import {loadDialog} from '../dialogRegistry';
import type {AddressViewModel, EditAddressDialogViewModel} from '../../../types';
import type {ReturnJobResult} from '../../../types/returnJob';

interface ReturnToSenderPayload {
    jobId: number;
    jobNumber: string;
    isUsTenant: boolean;
}

const editAddress = async (address: AddressViewModel, title: string): Promise<EditAddressDialogViewModel | null> =>
    (await loadDialog('EditAddress')).open(address, title, 'Use address');

const host = createDialogHost<ReturnToSenderPayload, ReturnJobResult | null>({
    containerId: 'react-return-to-sender-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <ReturnToSenderDialog
            open={open}
            jobId={payload.jobId}
            jobNumber={payload.jobNumber}
            isUsTenant={payload.isUsTenant}
            onClose={() => close(null)}
            onBooked={close}
            editAddress={editAddress}
            showToast={showToast}
        />
    ),
});

export function openReturnToSenderDialog(
    payload: {jobId: number; jobNumber: string; isUsTenant?: boolean},
    toastService?: ToastService,
): Promise<ReturnJobResult | null> {
    return host.open({...payload, isUsTenant: payload.isUsTenant ?? false}, toastService);
}

export const reactReturnToSenderDialog = {
    open: openReturnToSenderDialog,
};
