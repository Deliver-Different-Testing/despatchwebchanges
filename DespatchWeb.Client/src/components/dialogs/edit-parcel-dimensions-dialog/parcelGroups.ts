import type {ParcelDimensions, ParcelDimensionsTarget} from './types';

export interface ParcelItemType {
    name: string;
    quantity: number;
}

/** Keyed so removing a parcel from the middle doesn't shift React state onto its neighbours. */
export interface ParcelBarcode {
    key: string;
    value: string;
    /** Set for parcels the dialog loaded; unset for parcels added here. */
    loaded?: LoadedParcel;
}

export interface LoadedParcel {
    /** Position in the job's parcel list when the dialog opened. */
    origin: number;
    /** The parcel's line, so the save edits that line rather than matching by barcode or position. */
    itemId?: number;
}

/** Where a parcel goes in the saved order: beside the loaded parcel at `anchor`, before (-1), on (0) or after (1) it. */
export type SaveOrderKey = readonly [anchor: number, side: -1 | 0 | 1];

export interface ParcelGroup {
    id: string;
    itemName: string;
    length: string;
    depth: string;
    height: string;
    weight: string;
    cubic: string;
    barcodes: ParcelBarcode[];
    expandedBarcodes: boolean;
    representativeItemId?: number;
    /** Job-list position of the row's first loaded parcel; places parcels added after all of those were removed. */
    origin?: number;
}

export interface PendingRemoval {
    groupId: string;
    key: string;
    barcode: string;
    itemNumber: number;
}

export function newKey(): string {
    return Math.random().toString(36).slice(2);
}

export function newBarcode(value: string, loaded?: LoadedParcel): ParcelBarcode {
    return {key: newKey(), value, loaded};
}

export function parcelLabel({barcode, itemNumber}: Pick<PendingRemoval, 'barcode' | 'itemNumber'>): string {
    return barcode ? `Parcel ${barcode}` : `Item ${itemNumber}`;
}

export function newGroup(): ParcelGroup {
    return {
        id: newKey(),
        itemName: '',
        length: '',
        depth: '',
        height: '',
        weight: '',
        cubic: '',
        barcodes: [newBarcode('')],
        expandedBarcodes: false,
    };
}

export function nextBarcodeStart(groups: ParcelGroup[], jobNumber: string | number): number {
    const prefix = `${jobNumber}-`;
    let max = 0;
    for (const g of groups) {
        for (const {value} of g.barcodes) {
            if (value.startsWith(prefix)) {
                const n = parseInt(value.slice(prefix.length), 10);
                if (!isNaN(n) && n > max) max = n;
            }
        }
    }
    return max + 1;
}

export function parcelsToGroups(parcels: ParcelDimensions[], isPerJob: boolean): ParcelGroup[] {
    if (!parcels || parcels.length === 0) return [newGroup()];

    const map = new Map<string, ParcelGroup>();

    for (const [origin, p] of parcels.entries()) {
        const key = `${p.itemName ?? ''}|${p.length ?? ''}|${p.depth ?? ''}|${p.height ?? ''}|${p.weight ?? ''}`;
        if (map.has(key)) {
            const existing = map.get(key)!;
            existing.barcodes.push(newBarcode(p.barcode ?? '', {origin, itemId: p.itemId}));
            // Per Job: the stored per-parcel weight/volume were divided across barcodes when
            // saved — sum them back up so the row displays the job-total contribution again,
            // instead of the shrunken per-parcel value (which would otherwise keep dividing
            // further every time the dialog is reopened and re-saved).
            if (isPerJob) {
                if (p.weight != null) {
                    // Rounded so summing divided shares shows 10, not 9.999999999999998.
                    existing.weight = String(Number(((parseFloat(existing.weight || '0') || 0) + p.weight).toFixed(6)));
                }
                if (p.cubic != null) {
                    existing.cubic = String(Number(((parseFloat(existing.cubic || '0') || 0) + p.cubic).toFixed(6)));
                }
            }
        } else {
            map.set(key, {
                id: newKey(),
                itemName: p.itemName ?? '',
                length: p.length != null ? String(p.length) : '',
                depth: p.depth != null ? String(p.depth) : '',
                height: p.height != null ? String(p.height) : '',
                weight: p.weight != null ? String(p.weight) : '',
                cubic: p.cubic != null ? String(p.cubic) : '',
                barcodes: [newBarcode(p.barcode ?? '', {origin, itemId: p.itemId})],
                expandedBarcodes: false,
                representativeItemId: p.itemId,
                origin,
            });
        }
    }

    return Array.from(map.values());
}

// Matches the cubic formula used at booking time (booking repo's stockSize calc):
// L × W × H × factor, where factor converts in³ → ft³ for US tenants or cm³ → m³ for NZ.
// Used only to auto-suggest a starting Volume value from freshly entered dimensions —
// Volume itself is a plain editable field from then on, same as Weight.
export const CUBIC_FACTOR_US = 0.000579;
export const CUBIC_FACTOR_NZ = 0.000001;

export type ParcelGroupField = keyof Pick<ParcelGroup, 'itemName' | 'length' | 'depth' | 'height' | 'weight' | 'cubic'>;

export const TARGET_ID_PARAM = {job: 'jobId', bulk: 'bulkJobId', booking: 'bookingId'} as const;

export function targetIdOf(target: ParcelDimensionsTarget): number {
    switch (target.kind) {
        case 'job': return target.jobId;
        case 'bulk': return target.bulkJobId;
        case 'booking': return target.bookingId;
    }
}

export function groupsToParcels(groups: ParcelGroup[], dimensionUnit: string, isPerJob: boolean): ParcelDimensions[] {
    return groups.flatMap(g => {
        const length = g.length !== '' ? parseFloat(g.length) : undefined;
        const depth = g.depth !== '' ? parseFloat(g.depth) : undefined;
        const height = g.height !== '' ? parseFloat(g.height) : undefined;
        const rowWeight = g.weight !== '' ? parseFloat(g.weight) : undefined;
        const rowCubic = g.cubic !== '' ? parseFloat(g.cubic) : undefined;
        // Per Job: the entered weight/volume are the row's total contribution to the job, but
        // each barcode is still stored as its own parcel record — split them evenly so summing
        // the stored per-parcel values reconstructs the entered total instead of multiplying it
        // by quantity (parcelsToGroups sums them back up on reopen, so this round-trips cleanly).
        // Dimensions themselves are per-box measurements and aren't split.
        const weight = isPerJob && rowWeight != null && g.barcodes.length > 0
            ? Math.round((rowWeight / g.barcodes.length) * 10000) / 10000
            : rowWeight;
        const cubic = isPerJob && rowCubic != null && g.barcodes.length > 0
            ? Math.round((rowCubic / g.barcodes.length) * 10000) / 10000
            : rowCubic;
        const dimensions = length && depth && height
            ? `${length} × ${depth} × ${height} ${dimensionUnit}`
            : '';

        return g.barcodes.map(({value: barcode, loaded}, index) => ({
            parcel: {
                itemId: loaded?.itemId,
                itemName: g.itemName,
                length,
                depth,
                height,
                weight,
                cubic,
                dimensions,
                barcode: barcode || undefined,
            },
            sortKey: saveOrderKey(g, index),
        }));
    }).sort((a, b) => compareKeys(a.sortKey, b.sortKey))
        .map(entry => entry.parcel);
}

/**
 * Rows group identical parcels that weren't next to each other, so the save keeps the job's own order
 * (what the server stores) rather than the row order: each loaded parcel keeps its place, and an added
 * one goes before the next loaded parcel in its row, after the previous one, in the row's old slot when
 * every loaded parcel in it was removed, or last in a new row.
 */
function saveOrderKey({barcodes, origin: rowOrigin}: ParcelGroup, index: number): SaveOrderKey {
    const origins = barcodes.map(b => b.loaded?.origin);
    const own = origins[index];
    if (own != null) return [own, 0];
    const isOrigin = (o: number | undefined): o is number => o != null;
    const next = origins.slice(index + 1).find(isOrigin);
    if (next != null) return [next, -1];
    const previous = origins.slice(0, index).reverse().find(isOrigin);
    if (previous != null) return [previous, 1];
    return [rowOrigin ?? Number.POSITIVE_INFINITY, -1];
}

function compareKeys(a: SaveOrderKey, b: SaveOrderKey): number {
    return a[0] === b[0] ? a[1] - b[1] : a[0] < b[0] ? -1 : 1;
}
