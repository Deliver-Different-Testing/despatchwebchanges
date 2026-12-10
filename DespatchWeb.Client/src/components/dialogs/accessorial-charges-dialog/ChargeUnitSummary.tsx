import React from 'react';
import {Box, Group, Text} from '@mantine/core';
import {Lock} from 'lucide-react';
import {formatCurrencyOrDash as formatCurrency} from '../../../utils/currencyUtils';
import {Icon} from '../../common/icon/Icon';
import {isAutoPopulated} from './chargeCalculations';

export function renderLimits(charge: {
    minimumCharge?: number;
    maximumCharge?: number;
    minimumQuantity?: number;
    freeAllowance?: number;
    freeAllowanceUnitTypeName?: string;
    unitTypeName?: string;
}): React.ReactNode {
    const lines: string[] = [];
    if (charge.freeAllowance != null) {
        const unit = charge.freeAllowanceUnitTypeName ?? charge.unitTypeName ?? '';
        lines.push(`${charge.freeAllowance}${unit ? ` ${unit.toLowerCase()}` : ''} included`);
    }
    if (charge.minimumCharge != null) lines.push(`Min charge: ${formatCurrency(charge.minimumCharge)}`);
    if (charge.maximumCharge != null) lines.push(`Max charge: ${formatCurrency(charge.maximumCharge)}`);
    if (charge.minimumQuantity != null) lines.push(`Min qty: ${charge.minimumQuantity}`);
    if (lines.length === 0) return null;
    return (
        <>
            {lines.map((line) => (
                <Text key={line} size="xs" c="dimmed" display="block">{line}</Text>
            ))}
        </>
    );
}

export function ChargeUnitSummary({charge}: {
    charge: {
        chargeType: string;
        unitTypeName?: string;
        ratePerUnit?: number | null;
        percentageRate?: number | null;
    };
}): React.ReactElement {
    return (
        <>
            {charge.unitTypeName && (
                <Group gap={4} wrap="nowrap">
                    {isAutoPopulated(charge) && (
                        <Box c="dimmed" style={{display: 'flex'}}>
                            <Icon lucide={Lock} size={12}/>
                        </Box>
                    )}
                    <Text size="sm" c="dimmed">{charge.unitTypeName}</Text>
                </Group>
            )}
            {(charge.chargeType === 'hourly' || charge.chargeType === 'per_unit') && charge.ratePerUnit != null && (
                <Text size="sm" c="dimmed">
                    {'×'} {formatCurrency(charge.ratePerUnit)}
                </Text>
            )}
            {charge.chargeType === 'percentage' && charge.percentageRate != null && (
                <Text size="sm" c="dimmed">
                    {'×'} {charge.percentageRate}%
                </Text>
            )}
        </>
    );
}
