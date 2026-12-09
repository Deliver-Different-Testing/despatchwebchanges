import type {FC} from 'react';
import {Box, Text} from '@mantine/core';
import {Trash2} from 'lucide-react';
import type {PricingReasonMode} from '../../../api/tenantSettingsApi';
import {Icon} from '../../common/icon/Icon';
import {DialogShell, DialogHeader, DialogFooter, dialogSize, ReasonField, isReasonValid} from '../shared/mantine';

interface SplitDeleteItemDialogProps {
    opened: boolean;
    itemName: string | undefined;
    isDeleting: boolean;
    reason: string;
    reasonMode: PricingReasonMode;
    onReasonChange: (value: string) => void;
    onClose: () => void;
    onConfirm: () => void;
}

export const SplitDeleteItemDialog: FC<SplitDeleteItemDialogProps> = ({
    opened,
    itemName,
    isDeleting,
    reason,
    reasonMode,
    onReasonChange,
    onClose,
    onConfirm,
}) => (
    <DialogShell
        opened={opened}
        onClose={() => (!isDeleting ? onClose() : undefined)}
        size={dialogSize.sm}
        label="Delete price item?"
        zIndex={300}
    >
        <DialogHeader
            icon={<Icon lucide={Trash2}/>}
            title="Delete price item?"
            onClose={onClose}
            closeDisabled={isDeleting}
            variant="error"
        />
        <Box p="lg">
            <Text size="sm">
                {itemName
                    ? `"${itemName}" will be removed from every leg and the totals recalculated.`
                    : ''}
            </Text>
            <ReasonField mode={reasonMode} value={reason} onChange={onReasonChange} disabled={isDeleting}/>
        </Box>
        <DialogFooter
            onCancel={onClose}
            onConfirm={onConfirm}
            confirmLabel="Delete"
            confirmColor="red"
            confirmIcon={<Icon lucide={Trash2}/>}
            confirmDisabled={!isReasonValid(reason, reasonMode)}
            submitting={isDeleting}
        />
    </DialogShell>
);
