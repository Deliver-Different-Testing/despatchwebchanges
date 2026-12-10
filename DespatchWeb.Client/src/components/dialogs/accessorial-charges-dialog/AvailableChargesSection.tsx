import React from 'react';
import {Box, Checkbox, Group, Paper, Table, Text, TextInput, NumberInput} from '@mantine/core';
import {formatCurrencyOrDash as formatCurrency} from '../../../utils/currencyUtils';
import type {AccessorialChargeDto} from './types';
import {calculateAmount, isAutoPopulated} from './chargeCalculations';
import {ChargeUnitSummary, renderLimits} from './ChargeUnitSummary';

interface AvailableChargesSectionProps {
    availableCharges: AccessorialChargeDto[];
    selectedIds: Set<number>;
    availableInputMap: Record<number, string>;
    availableNotesMap: Record<number, string>;
    missingInputIds: Set<number>;
    isAddingCharges: boolean;
    getPercentageCalculationNote: (charge: AccessorialChargeDto) => string | null;
    handleToggleAvailable: (chargeId: number) => void;
    handleAvailableInputChange: (chargeId: number, value: string) => void;
    handleAvailableInputBlur: (chargeId: number) => void;
    handleAvailableNoteChange: (chargeId: number, value: string) => void;
}

export const AvailableChargesSection: React.FC<AvailableChargesSectionProps> = ({
    availableCharges,
    selectedIds,
    availableInputMap,
    availableNotesMap,
    missingInputIds,
    isAddingCharges,
    getPercentageCalculationNote,
    handleToggleAvailable,
    handleAvailableInputChange,
    handleAvailableInputBlur,
    handleAvailableNoteChange,
}) => (
        <Box>
            <Text fw={600} mb="xs">Add charges</Text>
            <Paper withBorder radius="md" style={{overflow: 'hidden'}}>
                <Table highlightOnHover>
                    <Table.Thead style={{backgroundColor: 'var(--mantine-color-gray-1)'}}>
                        <Table.Tr>
                            <Table.Th w={48} />
                            <Table.Th>Service</Table.Th>
                            <Table.Th>Description</Table.Th>
                            <Table.Th>Calculation</Table.Th>
                            <Table.Th ta="right">Amount</Table.Th>
                            <Table.Th>Notes</Table.Th>
                        </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                        {availableCharges.length === 0 ? (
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
                                            No charges in this group yet.
                                        </Text>
                                    </Box>
                                </Table.Td>
                            </Table.Tr>
                        ) : (
                            [...availableCharges].filter(c => !c.alreadyApplied).sort((a, b) => a.name.localeCompare(b.name)).map(charge => {
                                const isSelected = selectedIds.has(charge.accessorialChargeId);
                                return (
                                    <Table.Tr
                                        key={charge.accessorialChargeId}
                                        onClick={() => handleToggleAvailable(charge.accessorialChargeId)}
                                        style={{
                                            cursor: 'pointer',
                                            backgroundColor: isSelected
                                                ? 'var(--mantine-color-green-light)'
                                                : undefined,
                                        }}
                                    >
                                        <Table.Td>
                                            <Checkbox
                                                checked={isSelected}
                                                disabled={isAddingCharges}
                                                aria-label={`Select ${charge.name}`}
                                                onChange={() =>
                                                    handleToggleAvailable(charge.accessorialChargeId)
                                                }
                                                onClick={e => e.stopPropagation()}
                                            />
                                        </Table.Td>
                                        <Table.Td>
                                            <Text size="sm" fw={isSelected ? 600 : 400}>
                                                {charge.name}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td>
                                            <Text size="sm" c="dimmed">{charge.description}</Text>
                                        </Table.Td>
                                        <Table.Td onClick={e => e.stopPropagation()}>
                                            {charge.chargeType === 'flat' ? (
                                                <Text size="sm" c="dimmed">Flat fee</Text>
                                            ) : (
                                                <Box>
                                                    <Group gap="xs" wrap="nowrap">
                                                        <NumberInput
                                                            size="xs"
                                                            aria-label={`${charge.name} input value`}
                                                            value={availableInputMap[charge.accessorialChargeId] ?? ''}
                                                            onChange={value => handleAvailableInputChange(charge.accessorialChargeId, String(value ?? ''))}
                                                            onBlur={() => handleAvailableInputBlur(charge.accessorialChargeId)}
                                                            w={90}
                                                            disabled={!isSelected || isAddingCharges || isAutoPopulated(charge)}
                                                            min={charge.minimumQuantity ?? undefined}
                                                            error={isSelected && missingInputIds.has(charge.accessorialChargeId) ? 'Required' : undefined}
                                                        />
                                                        <ChargeUnitSummary charge={charge}/>
                                                    </Group>
                                                    {renderLimits(charge)}
                                                    {(() => {
                                                        const note = getPercentageCalculationNote(charge);
                                                        return note ? (
                                                            <Text size="xs" c="dimmed" display="block" mt={4} fs="italic">
                                                                {note}
                                                            </Text>
                                                        ) : null;
                                                    })()}
                                                </Box>
                                            )}
                                        </Table.Td>
                                        <Table.Td ta="right">
                                            {(() => {
                                                const raw = availableInputMap[charge.accessorialChargeId];
                                                const inputVal = raw !== undefined && raw !== '' ? parseFloat(raw) : NaN;
                                                if (charge.chargeType === 'flat') return formatCurrency(charge.baseRate);
                                                if (isNaN(inputVal)) return '—';
                                                return formatCurrency(
                                                    calculateAmount(charge, inputVal)
                                                );
                                            })()}
                                        </Table.Td>
                                        <Table.Td onClick={e => e.stopPropagation()}>
                                            <TextInput
                                                size="xs"
                                                placeholder="Notes"
                                                aria-label={`${charge.name} notes`}
                                                value={availableNotesMap[charge.accessorialChargeId] ?? ''}
                                                onChange={e =>
                                                    handleAvailableNoteChange(
                                                        charge.accessorialChargeId,
                                                        e.currentTarget.value
                                                    )
                                                }
                                                miw={120}
                                                disabled={!isSelected || isAddingCharges}
                                            />
                                        </Table.Td>
                                    </Table.Tr>
                                );
                            })
                        )}
                    </Table.Tbody>
                </Table>
            </Paper>
        </Box>
);
