/**
 * Manual Miles Address Dialog React Module
 *
 * Asks whether a job priced on manual miles keeps them or has them looked up again after an address change.
 */

import React from 'react';

import {ManualMilesAddressDialog} from './ManualMilesAddressDialog';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {createDialogHost} from '../../../utils/reactDialogHost';

export type ManualMilesAddressChoice = 'keep' | 'lookup';

interface ManualMilesAddressPayload {
    jobNumber: string;
    miles: number;
    unit: 'miles' | 'km';
}

const host = createDialogHost<ManualMilesAddressPayload, ManualMilesAddressChoice>({
    containerId: 'react-manual-miles-address-dialog-root',
    render: ({open, payload, close}) => islandTree(
        <ManualMilesAddressDialog
            open={open}
            jobNumber={payload.jobNumber}
            miles={payload.miles}
            unit={payload.unit}
            onKeep={() => close('keep')}
            onLookUp={() => close('lookup')}
        />
    ),
});

export function openManualMilesAddressDialog(payload: ManualMilesAddressPayload): Promise<ManualMilesAddressChoice> {
    return host.open(payload);
}

export const reactManualMilesAddressDialog = {
    open: openManualMilesAddressDialog,
};
