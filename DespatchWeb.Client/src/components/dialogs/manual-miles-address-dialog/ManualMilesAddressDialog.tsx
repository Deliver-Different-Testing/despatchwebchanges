import React from 'react';
import {Alert, Box, Text} from '@mantine/core';
import {Route} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import {DialogFooter, DialogHeader, DialogShell, dialogContentBg} from '../shared/mantine';

export interface ManualMilesAddressDialogProps {
    open: boolean;
    jobNumber: string;
    miles: number;
    unit: 'miles' | 'km';
    onKeep: () => void;
    onLookUp: () => void;
}

export const ManualMilesAddressDialog: React.FC<ManualMilesAddressDialogProps> = ({
    open,
    jobNumber,
    miles,
    unit,
    onKeep,
    onLookUp,
}) => {
    const label = unit === 'miles' ? 'miles' : 'distance';
    return (
        <DialogShell opened={open} onClose={onKeep} label="Address change on manual miles">
            <DialogHeader
                variant="warning"
                icon={<Icon lucide={Route}/>}
                title="Miles were set by hand"
                subtitle={jobNumber}
                onClose={onKeep}
            />
            <Box p="lg" style={{backgroundColor: dialogContentBg}}>
                <Alert color="orange" variant="light">
                    <Text size="sm">
                        {jobNumber} is priced on {miles.toFixed(1)} {unit}, which were set by hand. Should the new
                        address keep those {label}, or should the {label} be looked up again for the new route?
                    </Text>
                </Alert>
            </Box>
            <DialogFooter
                onCancel={onKeep}
                cancelLabel="Keep manual miles"
                onConfirm={onLookUp}
                confirmLabel="Look up again"
                confirmColor="orange"
            />
        </DialogShell>
    );
};
