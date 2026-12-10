import type {SplitPricingBasis} from '../../../api/splitJobApi';
import type {SplitPriceBreakdown, SplitPricingPreview} from '../../../types/splitJobs';

export type ShareEdits = Record<number, Record<number, number>>;
export type CostOverrideEdits = Record<number, Record<number, number | null>>;

export interface NormalizedAllocation {
    legKey: number;
    sharePercent: number;
    revenue: number;
    cost: number | null;
    costOverride: number | null;
    derivedCost: number | null;
}

export interface NormalizedItem {
    pricingBreakdownId: number;
    name: string;
    revenue: number;
    allocations: NormalizedAllocation[];
}

export interface NormalizedLeg {
    legKey: number;
    legLetter: string;
    jobOrDistanceText: string;
    label: string;
    subtitle: string;
    subtitleUnassigned: boolean;
    costLocked: boolean;
    costLockReason: string | null;
    overallSharePercent: number;
}

export interface NormalizedBreakdown {
    items: NormalizedItem[];
    legs: NormalizedLeg[];
    revenueLocked: boolean;
    shareLocked: boolean;
}

export const BASIS_LABELS: Record<SplitPricingBasis, string> = {
    RoadMiles: 'Split by road distance per leg',
    StraightLine: 'Split by straight-line distance per leg',
    UserConfirmed: 'Split by your adjusted shares',
    LegRates: "Split by each leg's calculated rate",
    EvenSplit: 'No distance available for either leg — split evenly',
};

export function normalizeEditBreakdown(breakdown: SplitPriceBreakdown): NormalizedBreakdown {
    return {
        items: breakdown.items.map((item) => ({
            pricingBreakdownId: item.pricingBreakdownId,
            name: item.name,
            revenue: item.revenue,
            allocations: item.allocations.map((a) => ({
                legKey: a.legJobId,
                sharePercent: a.sharePercent,
                revenue: a.revenue,
                cost: a.cost,
                costOverride: a.costOverride,
                derivedCost: a.derivedCost,
            })),
        })),
        legs: breakdown.legs.map((leg, index) => ({
            legKey: leg.jobId,
            legLetter: String.fromCharCode(65 + index),
            jobOrDistanceText: leg.jobNumber,
            label: leg.jobNumber,
            subtitle: leg.driverName ?? 'Unassigned',
            subtitleUnassigned: leg.driverName == null,
            costLocked: leg.costLocked,
            costLockReason: leg.costLockReason,
            overallSharePercent: 0,
        })),
        revenueLocked: breakdown.locks.revenueLocked,
        shareLocked: breakdown.locks.shareLocked,
    };
}

export function normalizeSplitPreview(
    preview: SplitPricingPreview,
    legCourierNames: (string | null)[] = [],
): NormalizedBreakdown {
    return {
        items: preview.parentLines.map((line) => ({
            pricingBreakdownId: line.pricingBreakdownId,
            name: line.name,
            revenue: line.revenue,
            allocations: preview.legs.map((leg) => {
                const legLine = leg.lines.find((l) => l.pricingBreakdownId === line.pricingBreakdownId);
                const cost = legLine?.cost ?? 0;
                return {
                    legKey: leg.sequence,
                    sharePercent: leg.sharePercent,
                    revenue: legLine?.revenue ?? 0,
                    cost,
                    costOverride: null,
                    derivedCost: cost,
                };
            }),
        })),
        legs: preview.legs.map((leg, index) => {
            const distanceText = leg.distance > 0 ? `road distance ${leg.distance} ${preview.distanceUnit}` : '';
            const courierName = legCourierNames[index] ?? null;
            const courierText = courierName ?? 'Unassigned';
            return {
                legKey: leg.sequence,
                legLetter: leg.letterSuffix,
                jobOrDistanceText: leg.distance > 0 ? `${leg.distance} ${preview.distanceUnit}` : '',
                label: `Leg ${leg.letterSuffix}`,
                subtitle: distanceText ? `${distanceText} · ${courierText}` : courierText,
                subtitleUnassigned: courierName == null,
                costLocked: false,
                costLockReason: null,
                overallSharePercent: leg.sharePercent,
            };
        }),
        revenueLocked: false,
        shareLocked: false,
    };
}

export interface PricingCell {
    legKey: number;
    revenue: number;
    cost: number;
    derivedCost: number;
    isOverridden: boolean;
    sharePercent: number;
}

export interface PricingRow {
    item: NormalizedItem;
    name: string;
    revenue: number;
    cells: PricingCell[];
    totalCost: number;
    totalDerivedCost: number;
    profit: number;
    margin: number;
    hasItemShareOverride: boolean;
}

export interface LegSummary {
    leg: NormalizedLeg;
    revenue: number;
    cost: number;
    margin: number;
    sharePercent: number;
    shareValue: number;
}
