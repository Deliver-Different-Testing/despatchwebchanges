import React from 'react';
import {ActionIcon, Badge, Box, Group, Paper, Table, Text, TextInput, NumberInput} from '@mantine/core';
import {Save, Trash2} from 'lucide-react';
import {formatCurrencyOrDash as formatCurrency} from '../../../utils/currencyUtils';
import {Icon} from '../../common/icon/Icon';
import type {JobAccessorialChargeDto} from './types';
import {formatChargeType, formatDistanceRule, isAutoPopulated, stageColor, type AppliedRowState} from './chargeCalculations';
import {ChargeUnitSummary, renderLimits} from './ChargeUnitSummary';

interface AppliedChargesSectionProps {
    appliedCharges: JobAccessorialChargeDto[];
    appliedRowState: Record<number, AppliedRowState>;
    isNzTenant: boolean;
    recalculate: (charge: JobAccessorialChargeDto, row: AppliedRowState) => number;
    setRowField: (id: number, field: keyof AppliedRowState, value: AppliedRowState[keyof AppliedRowState]) => void;
    handleAppliedInputBlur: (jobAccessorialChargeId: number, minimumQuantity: number | undefined) => void;
    requestSaveRow: (charge: JobAccessorialChargeDto) => void;
    requestDeleteRow: (charge: JobAccessorialChargeDto) => void;
}

export const AppliedChargesSection: React.FC<AppliedChargesSectionProps> = ({
    appliedCharges,
    appliedRowState,
    isNzTenant,
    recalculate,
    setRowField,
    handleAppliedInputBlur,
    requestSaveRow,
    requestDeleteRow,
}) => (
        <Box>
            <Text fw={600} mb="xs">Applied charges</Text>
            <Paper withBorder radius="md" style={{overflow: 'hidden'}}>
                <Table>
                    <Table.Thead style={{backgroundColor: 'var(--mantine-color-gray-1)'}}>
                        <Table.Tr>
                            <Table.Th>Service</Table.Th>
                            <Table.Th>Stage</Table.Th>
                            <Table.Th>Input / units</Table.Th>
                            <Table.Th ta="right">Amount</Table.Th>
                            <Table.Th>Notes</Table.Th>
                            <Table.Th ta="center">Actions</Table.Th>
                        </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                        {appliedCharges.length === 0 ? (
                            <Table.Tr>
                                <Table.Td colSpan={6}>
                                    <Box
                                        p="md"
                                        ta="center"
                                        style={{
                                            backgroundColor: 'var(--mantine-color-gray-1)',
                                            borderRadius: 'var(--mantine-radius-sm)',
                                        }}
                                    >
                                        <Text size="sm" c="dimmed" fs="italic">
                                            No charges have been applied to this job.
                                        </Text>
                                    </Box>
                                </Table.Td>
                            </Table.Tr>
                        ) : (
                            [...appliedCharges].sort((a, b) => a.name.localeCompare(b.name)).map(charge => {
                                const row = appliedRowState[charge.jobAccessorialChargeId];
                                if (!row) return null;
                                const needsInput = charge.chargeType !== 'flat';
                                return (
                                    <Table.Tr
                                        key={charge.jobAccessorialChargeId}
                                        style={row.isDirty
                                            ? {backgroundColor: 'var(--mantine-color-orange-light)'}
                                            : undefined}
                                    >
                                        <Table.Td>
                                            <Group gap={4} wrap="nowrap">
                                                <Text size="sm">{charge.name}</Text>
                                                {charge.alwaysApply && (
                                                    <Badge
                                                        size="xs"
                                                        color="gray"
                                                        title="Always included on this rate - cannot be removed"
                                                    >
                                                        ALWAYS
                                                    </Badge>
                                                )}
                                                {charge.appliedByRule && (
                                                    <Badge size="xs" color="gray" variant="light">
                                                        AUTO
                                                    </Badge>
                                                )}
                                            </Group>
                                            <Text size="xs" c="dimmed">
                                                {formatChargeType(charge.chargeType)}
                                            </Text>
                                            {charge.appliedByRule && (
                                                <Text size="xs" c="dimmed">
                                                    {formatDistanceRule(charge)}
                                                </Text>
                                            )}
                                        </Table.Td>
                                        <Table.Td>
                                            {charge.addedAtStage ? (
                                                <Badge
                                                    size="sm"
                                                    color={stageColor(charge.addedAtStage)}
                                                    style={{letterSpacing: '0.08em'}}
                                                >
                                                    {charge.addedAtStage.replace('_', ' ').toUpperCase()}
                                                </Badge>
                                            ) : '—'}
                                        </Table.Td>
                                        <Table.Td>
                                            {needsInput ? (
                                                <Box>
                                                    <Group gap="xs" wrap="nowrap">
                                                        <NumberInput
                                                            size="xs"
                                                            aria-label={`${charge.name} input value`}
                                                            value={row.inputValue}
                                                            onChange={value =>
                                                                setRowField(
                                                                    charge.jobAccessorialChargeId,
                                                                    'inputValue',
                                                                    String(value ?? '')
                                                                )
                                                            }
                                                            onBlur={() => handleAppliedInputBlur(charge.jobAccessorialChargeId, charge.minimumQuantity)}
                                                            w={90}
                                                            disabled={row.isSaving || row.isDeleting || isAutoPopulated(charge)}
                                                            min={charge.minimumQuantity ?? undefined}
                                                        />
                                                        <ChargeUnitSummary charge={charge}/>
                                                    </Group>
                                                    {renderLimits(charge)}
                                                </Box>
                                            ) : (
                                                <Text size="sm" c="dimmed">Flat fee</Text>
                                            )}
                                        </Table.Td>
                                        <Table.Td>
                                            <Text size="sm" mb={4}>
                                                {formatCurrency(
                                                    row.overrideAmount !== ''
                                                        ? parseFloat(row.overrideAmount)
                                                        : row.isDirty
                                                        ? recalculate(charge, row)
                                                        : (charge.overrideAmount ?? charge.calculatedAmount ?? undefined)
                                                )}
                                            </Text>
                                            <NumberInput
                                                size="xs"
                                                label="Override"
                                                value={row.overrideAmount}
                                                onChange={value => setRowField(charge.jobAccessorialChargeId, 'overrideAmount', String(value ?? ''))}
                                                w={110}
                                                disabled={row.isSaving || row.isDeleting}
                                                placeholder="Optional"
                                            />
                                            {!isNzTenant && (
                                                <>
                                                    <Text size="xs" c="dimmed" mt={6}>
                                                        Driver: {formatCurrency(
                                                            row.driverOverrideAmount !== ''
                                                                ? parseFloat(row.driverOverrideAmount)
                                                                : (charge.driverOverrideAmount ?? charge.driverCalculatedAmount ?? undefined)
                                                        )}
                                                    </Text>
                                                    <NumberInput
                                                        size="xs"
                                                        label="Driver override"
                                                        value={row.driverOverrideAmount}
                                                        onChange={value => setRowField(charge.jobAccessorialChargeId, 'driverOverrideAmount', String(value ?? ''))}
                                                        w={110}
                                                        disabled={row.isSaving || row.isDeleting}
                                                        placeholder="Optional"
                                                    />
                                                </>
                                            )}
                                        </Table.Td>
                                        <Table.Td>
                                            <TextInput
                                                size="xs"
                                                placeholder="Notes"
                                                aria-label={`${charge.name} notes`}
                                                value={row.notes}
                                                onChange={e =>
                                                    setRowField(
                                                        charge.jobAccessorialChargeId,
                                                        'notes',
                                                        e.currentTarget.value
                                                    )
                                                }
                                                miw={140}
                                                disabled={row.isSaving || row.isDeleting}
                                            />
                                        </Table.Td>
                                        <Table.Td>
                                            <Group gap={4} justify="center" wrap="nowrap">
                                                {row.isDirty && (
                                                    <ActionIcon
                                                        size="sm"
                                                        variant="subtle"
                                                        color="green"
                                                        onClick={() => requestSaveRow(charge)}
                                                        disabled={row.isSaving || row.isDeleting}
                                                        loading={row.isSaving}
                                                        aria-label="Save"
                                                    >
                                                        <Icon lucide={Save} size={16}/>
                                                    </ActionIcon>
                                                )}
                                                <ActionIcon
                                                    size="sm"
                                                    variant="subtle"
                                                    color="red"
                                                    onClick={() => requestDeleteRow(charge)}
                                                    disabled={row.isSaving || row.isDeleting || charge.alwaysApply}
                                                    loading={row.isDeleting}
                                                    aria-label={charge.alwaysApply ? 'Always included on this rate - cannot be removed' : 'Remove'}
                                                >
                                                    <Icon lucide={Trash2} size={16}/>
                                                </ActionIcon>
                                            </Group>
                                        </Table.Td>
                                    </Table.Tr>
                                );
                            })
                        )}
                    </Table.Tbody>
                    {appliedCharges.length > 0 && (
                        <Table.Tfoot style={{backgroundColor: 'var(--mantine-color-gray-0)'}}>
                            <Table.Tr>
                                <Table.Td colSpan={4} />
                                <Table.Td>
                                    <Text size="sm" c="dimmed">Total</Text>
                                    <Text size="sm" fw={700}>
                                        {formatCurrency(
                                            appliedCharges.reduce((sum, c) =>
                                                sum + (c.overrideAmount ?? c.calculatedAmount ?? 0), 0)
                                        )}
                                    </Text>
                                </Table.Td>
                                <Table.Td colSpan={2} />
                            </Table.Tr>
                        </Table.Tfoot>
                    )}
                </Table>
            </Paper>
        </Box>
);
