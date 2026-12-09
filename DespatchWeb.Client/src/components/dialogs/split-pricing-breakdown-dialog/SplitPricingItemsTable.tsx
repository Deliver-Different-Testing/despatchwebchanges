import {Fragment, type FC} from 'react';
import {ActionIcon, Badge, Button, Group, NumberInput, Paper, Stack, Table, Text, TextInput} from '@mantine/core';
import {Lock, Trash2} from 'lucide-react';
import {formatCurrency} from '../../../utils/currencyUtils';
import {Icon} from '../../common/icon/Icon';
import {getMarginColor} from '../shared/mantine';
import classes from './SplitPricingBreakdownDialog.module.css';
import type {NormalizedLeg, PricingRow} from './splitPricingBreakdownModel';

interface SplitPricingItemsTableProps {
    legs: NormalizedLeg[];
    rows: PricingRow[];
    canEdit: boolean;
    readOnly: boolean;
    revenueLocked: boolean;
    shareLocked: boolean;
    openShareItemId: number | null;
    onOpenShareItemChange: (itemId: number | null) => void;
    onNameChange: (itemId: number, value: string) => void;
    onRevenueChange: (itemId: number, value: number) => void;
    onShareChange: (itemId: number, legKey: number, value: number) => void;
    onResetItemShare: (itemId: number) => void;
    onCostChange: (itemId: number, legKey: number, value: number) => void;
    onResetCost: (itemId: number, legKey: number) => void;
    onDeleteItem: (itemId: number) => void;
}

export const SplitPricingItemsTable: FC<SplitPricingItemsTableProps> = ({
    legs,
    rows,
    canEdit,
    readOnly,
    revenueLocked,
    shareLocked,
    openShareItemId,
    onOpenShareItemChange,
    onNameChange,
    onRevenueChange,
    onShareChange,
    onResetItemShare,
    onCostChange,
    onResetCost,
    onDeleteItem,
}) => (
    <Paper withBorder radius="lg" className={classes.scrollArea}>
        <Table>
            <Table.Thead style={{backgroundColor: 'var(--mantine-color-gray-0)'}}>
                <Table.Tr>
                    <Table.Th className={`${classes.itemCell} ${classes.headerCell}`} c="dimmed">Item</Table.Th>
                    <Table.Th className={`${classes.revenueCell} ${classes.headerCell}`} c="dimmed" ta="right">Revenue</Table.Th>
                    <Table.Th c="dimmed" ta="center">Share</Table.Th>
                    {legs.map((leg) => (
                        <Table.Th key={leg.legKey} c="dimmed" ta="right" miw={130}>
                            <Stack gap={0} align="flex-end">
                                <Group gap={4} wrap="nowrap">
                                    <Text size="xs" fw={700} c="dimmed">{leg.label} cost</Text>
                                    {leg.costLocked && <Icon lucide={Lock} size={12}/>}
                                </Group>
                                {leg.subtitle && (
                                    <Text fz={9} c={leg.costLocked ? 'orange' : 'dimmed'} fw={500} tt="none">
                                        {leg.subtitle}
                                    </Text>
                                )}
                            </Stack>
                        </Table.Th>
                    ))}
                    <Table.Th c="dimmed" ta="right">Total cost</Table.Th>
                    <Table.Th c="dimmed" ta="right">Profit</Table.Th>
                    <Table.Th c="dimmed" ta="center">Margin</Table.Th>
                    {canEdit && <Table.Th c="dimmed" ta="center" w={60}/>}
                </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
                {rows.map(({item, name, revenue, cells, totalCost, profit, margin, hasItemShareOverride}) => (
                    <Fragment key={item.pricingBreakdownId}>
                        <Table.Tr>
                            <Table.Td className={classes.itemCell}>
                                {canEdit ? (
                                    <TextInput
                                        aria-label={`Name for ${item.name}`}
                                        value={name}
                                        onChange={(e) => onNameChange(item.pricingBreakdownId, e.currentTarget.value)}
                                        variant="unstyled"
                                        size="sm"
                                        styles={{input: {fontWeight: 500}}}
                                    />
                                ) : (
                                    <Text size="sm" fw={500}>{name}</Text>
                                )}
                            </Table.Td>
                            <Table.Td className={classes.revenueCell} ta="right">
                                <NumberInput
                                    aria-label={`Revenue for ${item.name}`}
                                    value={revenue}
                                    onChange={(value) => onRevenueChange(
                                        item.pricingBreakdownId, value === '' || value == null ? 0 : Number(value),
                                    )}
                                    min={0}
                                    step={0.01}
                                    decimalScale={2}
                                    disabled={revenueLocked || readOnly}
                                    hideControls
                                    size="xs"
                                />
                            </Table.Td>
                            <Table.Td ta="center">
                                <Button
                                    variant="default"
                                    size="compact-xs"
                                    aria-expanded={openShareItemId === item.pricingBreakdownId}
                                    onClick={() => onOpenShareItemChange(
                                        openShareItemId === item.pricingBreakdownId ? null : item.pricingBreakdownId,
                                    )}
                                    disabled={shareLocked || readOnly}
                                >
                                    {cells.map((c) => Math.round(c.sharePercent)).join(' / ')}
                                </Button>
                            </Table.Td>
                            {cells.map((cell) => (
                                <Table.Td key={cell.legKey} ta="right">
                                    <Stack gap={2} align="flex-end">
                                        <NumberInput
                                            aria-label={`Cost for ${item.name}, leg ${cell.legKey}`}
                                            value={cell.cost}
                                            onChange={(value) => onCostChange(
                                                item.pricingBreakdownId, cell.legKey,
                                                value === '' || value == null ? 0 : Number(value),
                                            )}
                                            min={0}
                                            step={0.01}
                                            decimalScale={2}
                                            disabled={readOnly || legs.find((l) => l.legKey === cell.legKey)?.costLocked}
                                            hideControls
                                            size="xs"
                                        />
                                        <Text size="xs" c="dimmed">rev {formatCurrency(cell.revenue)}</Text>
                                        {cell.isOverridden && (
                                            <Group gap={4} wrap="nowrap">
                                                <Text size="xs" c="orange">
                                                    was {formatCurrency(cell.derivedCost)}
                                                </Text>
                                                {canEdit && (
                                                    <Button
                                                        variant="subtle"
                                                        size="compact-xs"
                                                        onClick={() => onResetCost(item.pricingBreakdownId, cell.legKey)}
                                                    >
                                                        Reset
                                                    </Button>
                                                )}
                                            </Group>
                                        )}
                                    </Stack>
                                </Table.Td>
                            ))}
                            <Table.Td ta="right">
                                <Text size="sm" c="dimmed">{formatCurrency(totalCost)}</Text>
                            </Table.Td>
                            <Table.Td ta="right">
                                <Text size="sm" fw={600} c={profit >= 0 ? 'light-dark(var(--mantine-color-green-6), var(--mantine-color-green-4))' : 'light-dark(var(--mantine-color-red-6), var(--mantine-color-red-4))'}>
                                    {formatCurrency(profit)}
                                </Text>
                            </Table.Td>
                            <Table.Td ta="center">
                                {revenue > 0 && (
                                    <Badge size="sm" fw={600} miw={50} color={getMarginColor(margin)}>
                                        {margin.toFixed(0)}%
                                    </Badge>
                                )}
                            </Table.Td>
                            {canEdit && (
                                <Table.Td ta="center">
                                    <ActionIcon
                                        variant="light"
                                        color="red"
                                        aria-label={`Delete ${item.name}`}
                                        onClick={() => onDeleteItem(item.pricingBreakdownId)}
                                        disabled={revenueLocked}
                                    >
                                        <Icon lucide={Trash2} size={16}/>
                                    </ActionIcon>
                                </Table.Td>
                            )}
                        </Table.Tr>
                        {openShareItemId === item.pricingBreakdownId && (
                            <Table.Tr>
                                <Table.Td colSpan={cells.length + (canEdit ? 7 : 6)}>
                                    <Group gap="lg" wrap="wrap" p="sm" align="flex-end">
                                        <Text size="xs" fw={600} c="dimmed">Share of &quot;{name}&quot; per leg</Text>
                                        {cells.map((cell) => (
                                            <NumberInput
                                                key={cell.legKey}
                                                label={legs.find((l) => l.legKey === cell.legKey)?.label}
                                                value={cell.sharePercent}
                                                onChange={(value) => onShareChange(
                                                    item.pricingBreakdownId, cell.legKey,
                                                    value === '' || value == null ? 0 : Number(value),
                                                )}
                                                min={0}
                                                max={100}
                                                step={1}
                                                disabled={shareLocked || readOnly}
                                                size="xs"
                                                w={110}
                                                rightSection={<Text size="xs" c="dimmed">%</Text>}
                                            />
                                        ))}
                                        {canEdit && hasItemShareOverride && (
                                            <Button
                                                variant="subtle"
                                                size="compact-xs"
                                                onClick={() => onResetItemShare(item.pricingBreakdownId)}
                                                disabled={shareLocked}
                                            >
                                                Reset to overall split
                                            </Button>
                                        )}
                                    </Group>
                                </Table.Td>
                            </Table.Tr>
                        )}
                    </Fragment>
                ))}
            </Table.Tbody>
        </Table>
    </Paper>
);
