import type {FC} from 'react';
import {Badge, Group, NumberInput, Paper, Stack, Text} from '@mantine/core';
import {Lock} from 'lucide-react';
import {formatCurrency} from '../../../utils/currencyUtils';
import {Icon} from '../../common/icon/Icon';
import {getMarginColor} from '../shared/mantine';
import type {LegSummary} from './splitPricingBreakdownModel';

const LEG_HUES: Record<string, string> = {
    A: 'var(--mantine-color-reflex-6)',
    B: 'var(--mantine-color-green-7)',
    C: 'var(--mantine-color-orange-8)',
    D: 'var(--mantine-color-grape-6)',
};
const DEFAULT_LEG_HUE = 'var(--mantine-color-gray-6)';

interface SplitLegSummaryCardsProps {
    legSummaries: LegSummary[];
    highlightLegId: number | undefined;
    shareLocked: boolean;
    readOnly: boolean;
    onLegShareChange: (legKey: number, value: number) => void;
}

export const SplitLegSummaryCards: FC<SplitLegSummaryCardsProps> = ({
    legSummaries,
    highlightLegId,
    shareLocked,
    readOnly,
    onLegShareChange,
}) => (
    <Group gap="sm" mb="lg" wrap="wrap">
        {legSummaries.map(({leg, revenue, cost, margin, shareValue}) => {
            const hue = LEG_HUES[leg.legLetter] ?? DEFAULT_LEG_HUE;
            const isUnassigned = leg.subtitleUnassigned;
            const isHighlighted = leg.legKey === highlightLegId;
            return (
                <Paper
                    key={leg.legKey}
                    withBorder
                    radius="md"
                    p="sm"
                    style={{
                        flex: '1 1 200px',
                        borderLeft: `3px solid ${hue}`,
                        ...(isHighlighted
                            ? {outline: `2px solid ${hue}`, outlineOffset: -1, backgroundColor: 'var(--mantine-color-gray-0)'}
                            : {}),
                    }}
                >
                    <Group gap={6} wrap="nowrap" mb={2}>
                        <Badge size="sm" radius="sm" style={{backgroundColor: hue, color: 'white'}}>
                            Leg {leg.legLetter}
                        </Badge>
                        <Text fw={700} size="sm">{leg.jobOrDistanceText}</Text>
                        {isHighlighted && <Badge size="xs" variant="filled" color="gray">This job</Badge>}
                    </Group>
                    {leg.subtitle && (
                        <Text
                            size="xs"
                            c={isUnassigned ? 'orange' : 'dimmed'}
                            fw={isUnassigned ? 600 : 400}
                            mb={6}
                        >
                            {leg.subtitle}
                        </Text>
                    )}
                    <Group gap="md" wrap="nowrap" mt={4}>
                        {[['Revenue', formatCurrency(revenue)], ['Cost', formatCurrency(cost)]].map(([k, v]) => (
                            <Stack gap={0} key={k}>
                                <Text size="xs" c="dimmed" fw={700} tt="uppercase">{k}</Text>
                                <Text size="sm" fw={700}>{v}</Text>
                            </Stack>
                        ))}
                        <Stack gap={0}>
                            <Text size="xs" c="dimmed" fw={700} tt="uppercase">Margin</Text>
                            <Badge size="sm" color={getMarginColor(margin)}>{margin.toFixed(1)}%</Badge>
                        </Stack>
                    </Group>
                    <Group
                        gap="xs"
                        wrap="nowrap"
                        mt={8}
                        pt={8}
                        style={{borderTop: '1px dashed var(--mantine-color-gray-3)'}}
                    >
                        <Text size="xs" c="dimmed" fw={700} tt="uppercase">Share %</Text>
                        <NumberInput
                            aria-label={`Share % for ${leg.label}`}
                            value={Math.round(shareValue)}
                            onChange={(value) => onLegShareChange(
                                leg.legKey, value === '' || value == null ? 0 : Number(value),
                            )}
                            min={0}
                            max={100}
                            step={1}
                            disabled={shareLocked || readOnly}
                            size="xs"
                            w={70}
                        />
                    </Group>
                    {leg.costLocked && (
                        <Badge
                            mt={8}
                            size="xs"
                            variant="outline"
                            color="gray"
                            leftSection={<Icon lucide={Lock} size={10}/>}
                        >
                            {leg.costLockReason ?? 'Locked'}
                        </Badge>
                    )}
                </Paper>
            );
        })}
    </Group>
);
