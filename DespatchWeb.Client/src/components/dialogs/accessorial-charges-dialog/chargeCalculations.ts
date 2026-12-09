import type {JobAccessorialChargeDto} from './types';

export interface AppliedRowState {
    inputValue: string;
    itemCount: string;
    notes: string;
    overrideAmount: string;
    driverOverrideAmount: string;
    isDirty: boolean;
    isSaving: boolean;
    isDeleting: boolean;
}

export function patchRow(
    rows: Record<number, AppliedRowState>,
    id: number,
    patch: Partial<AppliedRowState>,
): Record<number, AppliedRowState> {
    const row = rows[id];
    return row ? {...rows, [id]: {...row, ...patch}} : rows;
}

const AUTO_UNIT_TYPES = ['Pounds', 'Kilograms', 'Quantity'];

export function calculateAmount(
    charge: {
        chargeType: string;
        baseRate?: number;
        ratePerUnit?: number;
        percentageRate?: number;
        freeAllowance?: number;
        unitTypeName?: string;
        freeAllowanceUnitTypeName?: string;
        minimumQuantity?: number;
        minimumCharge?: number;
        maximumCharge?: number;
    },
    inputValue: number,
    itemCount: number = 1
): number {
    let amount = 0;
    switch (charge.chargeType) {
        case 'flat':
            amount = charge.baseRate ?? 0;
            break;
        case 'per_unit':
        case 'hourly': {
            let billable = inputValue;
            if (charge.freeAllowance != null) {
                let freeAllowance = charge.freeAllowance;
                const inputUnit = (charge.unitTypeName ?? '').toLowerCase();
                const freeUnit = (charge.freeAllowanceUnitTypeName ?? '').toLowerCase();
                if (inputUnit === 'hour' && freeUnit === 'minute') freeAllowance /= 60;
                else if (inputUnit === 'minute' && freeUnit === 'hour') freeAllowance *= 60;
                billable = Math.max(0, billable - freeAllowance);
            }
            if (charge.minimumQuantity != null && billable < charge.minimumQuantity) billable = charge.minimumQuantity;
            amount = billable * itemCount * (charge.ratePerUnit ?? 0);
            break;
        }
        case 'percentage':
            amount = inputValue * ((charge.percentageRate ?? 0) / 100);
            break;
        case 'quote_based':
            amount = inputValue;
            break;
    }
    if (charge.minimumCharge != null && amount < charge.minimumCharge) amount = charge.minimumCharge;
    if (charge.maximumCharge != null && amount > charge.maximumCharge) amount = charge.maximumCharge;
    return amount;
}

export function formatChargeType(chargeType: string): string {
    switch (chargeType) {
        case 'flat':        return 'Flat fee';
        case 'per_unit':
        case 'hourly':      return 'Per unit';
        case 'percentage':  return 'Percentage';
        case 'quote_based': return 'Quote based';
        default:            return chargeType;
    }
}

export function formatDistanceRule(charge: JobAccessorialChargeDto): string {
    if (charge.distanceOverMiles == null) return 'Added automatically by a distance rule';
    return charge.distanceUpToMiles == null
        ? `Added automatically: over ${charge.distanceOverMiles} mi`
        : `Added automatically: over ${charge.distanceOverMiles} and up to ${charge.distanceUpToMiles} mi`;
}

export function stageColor(stage?: string): 'info' | 'warning' | 'default' {
    switch (stage) {
        case 'booking':  return 'info';
        case 'dispatch': return 'warning';
        default:         return 'default';
    }
}

export function isAutoPopulated(charge: { chargeType: string; unitTypeName?: string }): boolean {
    return AUTO_UNIT_TYPES.includes(charge.unitTypeName ?? '') ||
        charge.chargeType === 'percentage';
}
