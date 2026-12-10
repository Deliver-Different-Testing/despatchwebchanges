import React from 'react';
import {Box} from '@mantine/core';
import {Save, Trash2} from 'lucide-react';
import {DialogShell, DialogHeader, DialogFooter, ReasonField, isReasonValid, dialogSize} from '../shared/mantine';
import {Icon} from '../../common/icon/Icon';
import type {usePricingReasonMode} from '../../../hooks/usePricingReasonMode';
import type {ReasonPrompt} from './useAccessorialChargesState';

interface ReasonPromptDialogProps {
    reasonPrompt: ReasonPrompt | null;
    reasonText: string;
    reasonMode: ReturnType<typeof usePricingReasonMode>;
    onReasonTextChange: (value: string) => void;
    onCancel: () => void;
    onConfirm: () => void;
}

export const ReasonPromptDialog: React.FC<ReasonPromptDialogProps> = ({reasonPrompt, reasonText, reasonMode, onReasonTextChange, onCancel, onConfirm}) => (
    <DialogShell
        opened={reasonPrompt !== null}
        onClose={() => onCancel()}
        size={dialogSize.sm}
        label={reasonPrompt?.kind === 'delete' ? 'Remove charge?' : reasonPrompt?.kind === 'add' ? 'Reason for adding' : 'Reason for price change'}
        zIndex={300}
    >
        <DialogHeader
            icon={<Icon lucide={reasonPrompt?.kind === 'delete' ? Trash2 : Save}/>}
            title={reasonPrompt?.kind === 'delete' ? 'Remove charge?' : reasonPrompt?.kind === 'add' ? 'Reason for adding' : 'Reason for price change'}
            subtitle={reasonPrompt?.charge?.name}
            onClose={() => onCancel()}
            variant={reasonPrompt?.kind === 'delete' ? 'error' : undefined}
        />
        <Box p="lg">
            <ReasonField mode={reasonMode} value={reasonText} onChange={onReasonTextChange} autoFocus/>
        </Box>
        <DialogFooter
            onCancel={() => onCancel()}
            onConfirm={onConfirm}
            confirmLabel={reasonPrompt?.kind === 'delete' ? 'Remove' : reasonPrompt?.kind === 'add' ? 'Add' : 'Save'}
            confirmColor={reasonPrompt?.kind === 'delete' ? 'red' : undefined}
            confirmDisabled={!isReasonValid(reasonText, reasonMode)}
        />
    </DialogShell>
);
