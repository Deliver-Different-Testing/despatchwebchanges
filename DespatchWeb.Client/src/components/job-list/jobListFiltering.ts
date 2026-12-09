import dayjs from 'dayjs';
import type {JobCategory, DispatchJob, JobListSort} from '../../types/dispatchJob';
import type {AddressViewModel} from '../../types/address';
import {flattenLineFormat, formatAddressWithFields, getDeliveryAddressUs, getPickupAddressUs} from './jobAddressFormat';
import {isDone, isUrgent, needsDispatch, priorityRank} from './jobListHelpers';
import type {EffectiveAddressFormat} from './addressFormatPreferences';

export function matchesCategory(job: DispatchJob, category: JobCategory, undeliverableIsDone: boolean): boolean {
    switch (category) {
        case 'needs-dispatch':
            return needsDispatch(job);
        case 'in-progress':
            return !isDone(job, undeliverableIsDone);
        case 'delivered':
            return isDone(job, undeliverableIsDone);
        default:
            return true;
    }
}

// Hoisted helpers to avoid closure allocation per matchesSearch call
function safeIncludes(value: unknown, q: string): boolean {
    if (value === null || value === undefined) return false;
    return String(value).toLowerCase().includes(q);
}

function searchAddress(address: AddressViewModel | undefined, q: string): boolean {
    if (!address) return false;
    return (
        safeIncludes(address.addressLine1, q) ||
        safeIncludes(address.addressLine2, q) ||
        safeIncludes(address.addressLine3, q) ||
        safeIncludes(address.addressLine4, q) ||
        safeIncludes(address.addressLine5, q) ||
        safeIncludes(address.addressLine6, q) ||
        safeIncludes(address.addressLine7, q) ||
        safeIncludes(address.addressLine8, q) ||
        safeIncludes(address.fullAddress, q)
    );
}

export function matchesSearch(job: DispatchJob, query: string): boolean {
    if (!query) return true;
    // query is already lowercased and trimmed by the caller
    return (
        safeIncludes(job.jobNo, query) ||
        safeIncludes(job.client, query) ||
        safeIncludes(job.refA, query) ||
        safeIncludes(job.statusName, query) ||
        safeIncludes(job.assignedCourier?.text, query) ||
        safeIncludes(job.pickupContact, query) ||
        safeIncludes(job.deliveryContact, query) ||
        searchAddress(job.pickupAddress, query) ||
        searchAddress(job.deliveryAddress, query) ||
        safeIncludes(job.speed, query) ||
        safeIncludes(job.notify, query) ||
        safeIncludes(job.conNote, query) ||
        safeIncludes(job.assignedAgent?.agentName, query) ||
        safeIncludes(job.assignedFlight?.flightNumber, query)
    );
}

/** `null` means "no value to order by" — those rows sink to the bottom whichever way the sort runs. */
function getSortValue(
    job: DispatchJob,
    column: string,
    isUsCustomer?: boolean,
    addressFormat?: EffectiveAddressFormat,
): string | number | null {
    switch (column) {
        case 'date':
            return job.booked ? dayjs(job.booked).startOf('day').valueOf() : 0;
        case 'time': {
            if (job.booked && job.time) {
                const bookedDate = dayjs(job.booked);
                const timeOnly = dayjs(job.time);
                return bookedDate.hour(timeOnly.hour()).minute(timeOnly.minute()).second(timeOnly.second()).valueOf();
            }
            return job.time ? dayjs(job.time).valueOf() : (job.booked ? dayjs(job.booked).valueOf() : 0);
        }
        case 'speed':
            return job.speed || '';
        case 'vehicle':
            return job.vehicle?.text || '';
        case 'jobNo':
            return job.jobNo || '';
        case 'client':
            return job.client || '';
        case 'refA':
            return job.refA || '';
        case 'pickup':
            return addressFormat?.pickup
                ? formatAddressWithFields(job.pickupAddress, flattenLineFormat(addressFormat.pickup), job.from)
                : getPickupAddressUs(job);
        case 'delivery':
            return addressFormat?.delivery
                ? formatAddressWithFields(job.deliveryAddress, flattenLineFormat(addressFormat.delivery), job.toAddress)
                : getDeliveryAddressUs(job);
        case 'courier':
            return isUsCustomer
                ? (job.courierData?.courierName || job.assignedCourier?.text || job.networkPartnerName || '')
                : String(job.courierData?.courierNumber || job.assignedCourier?.id || job.networkPartnerName || '');
        case 'remaining':
            return job.remain ?? null;
        case 'status':
            return job.status || job.statusName || '';
        case 'isArchived':
            return job.isArchived ? 1 : 0;
        case 'priority':
            return priorityRank(job);
        default:
            return '';
    }
}

export function sortJobs(
    jobs: DispatchJob[],
    sortState: JobListSort,
    isUsCustomer?: boolean,
    addressFormat?: EffectiveAddressFormat,
): DispatchJob[] {
    const sorted = [...jobs];

    if (!sortState.column || !sortState.direction) {
        // Default: urgent first, then by delivery time
        // Pre-compute valueOf for each job to avoid repeated dayjs construction during sort
        const timeCache = new Map<number, number>();
        for (const job of sorted) {
            timeCache.set(job.id, job.time ? dayjs(job.time).valueOf() : (job.booked ? dayjs(job.booked).valueOf() : 0));
        }
        return sorted.sort((a, b) => {
            const aUrgent = isUrgent(a);
            const bUrgent = isUrgent(b);
            if (aUrgent && !bUrgent) return -1;
            if (!aUrgent && bUrgent) return 1;
            return (timeCache.get(a.id) ?? 0) - (timeCache.get(b.id) ?? 0);
        });
    }

    // Pre-compute sort values once (O(n)) instead of recomputing in every comparison (O(n log n))
    const col = sortState.column!;
    const sortCache = new Map<number, string | number | null>();
    for (const job of sorted) {
        sortCache.set(job.id, getSortValue(job, col, isUsCustomer, addressFormat));
    }

    return sorted.sort((a, b) => {
        const aValue = sortCache.get(a.id)!;
        const bValue = sortCache.get(b.id)!;

        // Ahead of the direction flip, so a value-less row stays last both ways.
        if (aValue === null || bValue === null) {
            if (aValue === bValue) return 0;
            return aValue === null ? 1 : -1;
        }

        let comparison: number;
        if (typeof aValue === 'string' && typeof bValue === 'string') {
            comparison = aValue.localeCompare(bValue);
        } else if (typeof aValue === 'number' && typeof bValue === 'number') {
            comparison = aValue - bValue;
        } else {
            comparison = String(aValue).localeCompare(String(bValue));
        }

        return sortState.direction === 'desc' ? -comparison : comparison;
    });
}
