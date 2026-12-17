/**
 * The schedule editor's leg model, copied type-for-type from
 * routed-operations RoutedOperations.Client/src/components/schedules-new/ChainBuilder.tsx
 * (commit ed3c5c1, see reference/ and SOURCES.md). Do not rename fields: a design that reads
 * these types reads the real editor's data.
 */

export type LegType = 'collection' | 'depot' | 'linehaul' | 'delivery';

export interface CollectionLeg {
    type: 'collection';
    speedId: number | null;
    postcodeGroupId: number | null;
    zones: number[];
}

export interface DepotLeg {
    type: 'depot';
    depotId: number | null;
    clientAddress: boolean;
    directOrigin: boolean;
    originRegionId: number | null;
    storageState: number | null;
}

export interface LinehaulLeg {
    type: 'linehaul';
    linehaulRunId: number | null;
    fromDepotId: number | null;
    toDepotId: number | null;
    dayOffset: number;
    transitMinutes: number;
    speedId: number | null;
    amount: number | null;
    amountPercentage: number | null;
    insertToBulk: boolean | null;
    applyDiscount: boolean | null;
    applyAddOnPercentage: boolean | null;
    chargePerConsignment?: boolean;
    billedAmount?: number | null;
    billedAmountPercentage?: number | null;
    name: string | null;
    active: boolean;
    weekDay: number[] | null;
    dropOffLocationId: number | null;
    fromClientAddress: boolean | null;
}

export interface DeliveryLeg {
    type: 'delivery';
    regionId: number;
    speedId: number | null;
    postcodeGroupId: number | null;
    zones: number[];
}

export type Leg = CollectionLeg | DepotLeg | LinehaulLeg | DeliveryLeg;

/** Lookups the editor already loads (depots, speeds, linehaul runs), reduced to what a picture needs. */
export interface ScheduleLookups {
    scheduleName: string;
    clientName: string;
    clientPlace: string;
    runsOn: string;
    depots: Record<number, {name: string; place: string; isAirport?: boolean}>;
    speeds: Record<number, string>;
    /** Linehaul runs. mode is NOT stored today: the editor cannot tell a flight from a truck. */
    runs: Record<number, {name: string; mode: 'truck' | 'flight' | 'agent'; carrier?: string; departs?: string}>;
    deliveryAreas: Record<number, string>;
}
