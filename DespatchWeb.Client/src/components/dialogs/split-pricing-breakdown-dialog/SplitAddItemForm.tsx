import type {FC} from 'react';
import {Box, Button, Group, NumberInput, Paper, TextInput} from '@mantine/core';
import {DollarSign} from 'lucide-react';
import type {PricingReasonMode} from '../../../api/tenantSettingsApi';
import {Icon} from '../../common/icon/Icon';
import {ReasonField, isReasonValid} from '../shared/mantine';

const moneyIcon = <Icon lucide={DollarSign} size={16}/>;

interface SplitAddItemFormProps {
    name: string;
    revenue: number | '';
    reason: string;
    reasonMode: PricingReasonMode;
    isSaving: boolean;
    onNameChange: (value: string) => void;
    onRevenueChange: (value: number | '') => void;
    onReasonChange: (value: string) => void;
    onAdd: () => void;
    onCancel: () => void;
}

export const SplitAddItemForm: FC<SplitAddItemFormProps> = ({
    name,
    revenue,
    reason,
    reasonMode,
    isSaving,
    onNameChange,
    onRevenueChange,
    onReasonChange,
    onAdd,
    onCancel,
}) => (
    <Paper withBorder radius="md" p="md" mb="md">
        <Group gap="md" align="flex-end" wrap="wrap">
            <TextInput
                label="Item name"
                value={name}
                onChange={(e) => onNameChange(e.currentTarget.value)}
                required
                style={{flex: 2, minWidth: 180}}
            />
            <NumberInput
                label="Revenue"
                value={revenue}
                onChange={(value) => onRevenueChange(value === '' || value == null ? '' : Number(value))}
                min={0}
                step={0.01}
                decimalScale={2}
                leftSection={moneyIcon}
                style={{flex: 1, minWidth: 140}}
            />
            <Box style={{flexBasis: '100%'}}>
                <ReasonField mode={reasonMode} value={reason} onChange={onReasonChange} disabled={isSaving}/>
            </Box>
            <Group gap="xs">
                <Button variant="default" onClick={onCancel} disabled={isSaving}>
                    Cancel
                </Button>
                <Button
                    onClick={onAdd}
                    disabled={!name.trim() || !isReasonValid(reason, reasonMode)}
                    loading={isSaving}
                >
                    Add
                </Button>
            </Group>
        </Group>
    </Paper>
);
