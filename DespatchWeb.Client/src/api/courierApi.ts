/**
 * Courier API Service
 *
 * React-native API service for courier-related operations.
 */

import {apiClient} from './client';
import {type CourierSuggestion, type TimeZoneOption} from '../types';
import type {IAvailableCourierPosition, ITruckCourierStatus} from '../types/interfaces/courier.interface';
import type {IClearListViewModel} from '../types/interfaces/job.interface';
import type {ClearListEnvelopeData} from '../components/common/dispatch-map/DispatchMap.types';
import type {FleetOption} from '../types/driverManagement';
import type {IDriverWorkOverview} from '../components/common/current-work-all-drivers';
import {formatDateForApiWithTzs} from '../utils/dateUtils';
import type {Dayjs} from 'dayjs';
import {type RequestOptions} from "./requestOptions";

export interface EarlyFinishReason {
    id: number;
    name: string;
}

export interface EarlyFinishOptions {
    /** False when the caller lacks dw-driver-early-finish. */
    available: boolean;
    reasons: EarlyFinishReason[];
}

/** Whether the caller may record a driver early finish, and the reasons to offer. */
export async function fetchEarlyFinishOptions(options?: RequestOptions): Promise<EarlyFinishOptions> {
    return apiClient.get<EarlyFinishOptions>('courier/GetEarlyFinishOptions', undefined, options);
}

/** Record that a driver finished early / disappeared / broke down. `finishTime` is tenant-local "YYYY-MM-DDTHH:mm". */
export async function recordEarlyFinish(
    request: {courierId: number; reasonId: number; finishTime: string; note?: string},
): Promise<void> {
    await apiClient.post<void>('courier/RecordEarlyFinish', request);
}

/**
 * Search for active couriers
 */
export async function searchActiveCouriers(searchText: string, options?: RequestOptions): Promise<CourierSuggestion[]> {
    return apiClient.get<CourierSuggestion[]>('courier/AllActiveSearch', {
        searchTerm: searchText,
    }, options);
}

/**
 * Search for active couriers with extended filtering (dgOnly, loggedInOnly)
 */
export async function searchActiveCouriersExtended(
    searchText: string,
    options?: { dgOnly?: boolean; loggedInOnly?: boolean } & RequestOptions
): Promise<CourierSuggestion[]> {
    const params: Record<string, string | boolean> = { searchTerm: searchText };
    if (options?.dgOnly) params.dgOnly = true;
    if (options?.loggedInOnly) params.loggedInOnly = true;
    return apiClient.get<CourierSuggestion[]>('courier/AllActiveSearch', params, options);
}

/**
 * Look a courier up by their exact code. Mirrors the V1
 * DispatchCoreService.getExactCourierMatch (`GET courier/GetExactCourierByCode`),
 * which backs typing a code and pressing Enter. Resolves to null when no active
 * courier has that code.
 */
export async function getExactCourierByCode(
    courierCode: string,
    options?: RequestOptions,
): Promise<CourierSuggestion | null> {
    const courier = await apiClient.get<CourierSuggestion | null>('courier/GetExactCourierByCode', {
        courierCode,
    }, options);
    return courier?.id ? courier : null;
}

/**
 * Get timezone options
 */
export async function getTimeZoneOptions(options?: RequestOptions): Promise<TimeZoneOption[]> {
    return apiClient.get<TimeZoneOption[]>('job/GetTimeZoneOptions', undefined, options);
}

/**
 * Get the "all drivers" work overview (driver + job count) for the Current Work
 * panel. Mirrors the V1 DispatchCoreService.getDriverWorkOverview.
 */
export async function fetchDriverWorkOverview(options?: RequestOptions): Promise<IDriverWorkOverview[]> {
    return apiClient.get<IDriverWorkOverview[]>('courier/GetDriverWorkOverview', undefined, options);
}

/**
 * Get a courier's truck loading status (pallet/weight capacity). Mirrors V1
 * DispatchCoreService.truckCourierStatus (`GET courier/TruckCourierStatus`).
 */
export async function fetchTruckCourierStatus(
    courierId: number,
    options?: RequestOptions,
): Promise<ITruckCourierStatus> {
    return apiClient.get<ITruckCourierStatus>('courier/TruckCourierStatus', {courierId}, options);
}

/**
 * Get the driver-locations clear list for the given dispatch views and date
 * range. Mirrors the V1 DispatchCoreService.getDriverLocations (`GET courier`).
 */
export async function fetchDriverLocations(
    params: {despatchViewIds: number[]; startDate?: Dayjs; endDate?: Dayjs; useTime?: boolean},
    options?: RequestOptions,
): Promise<IClearListViewModel> {
    return apiClient.get<IClearListViewModel>('courier', {
        despatchViewIds: params.despatchViewIds,
        startDate: params.startDate ? formatDateForApiWithTzs(params.startDate) : undefined,
        endDate: params.endDate ? formatDateForApiWithTzs(params.endDate) : undefined,
        useTime: params.useTime ?? false,
    }, options);
}

/**
 * Get available courier locations within bounds
 */
export async function getAvailableCourierLocations(
    minLng: number,
    minLat: number,
    maxLng: number,
    maxLat: number,
    courierFleetIds?: number[],
    options?: RequestOptions
): Promise<IAvailableCourierPosition[]> {
    const params: Record<string, unknown> = {minLng, minLat, maxLng, maxLat};
    if (courierFleetIds && courierFleetIds.length > 0) {
        params.courierFleetIds = courierFleetIds;
    }
    return apiClient.get<IAvailableCourierPosition[]>('courier/AvailableCourierLocation', params, options);
}

/**
 * Get all courier fleets as id/text options for selectors
 */
export async function getAllFleetOptions(options?: RequestOptions): Promise<FleetOption[]> {
    return apiClient.get<FleetOption[]>('courier/GetAllFleetOptions', undefined, options);
}

/**
 * Get envelope (bounding box) for a clear list area
 */
export async function getClearListEnvelope(clearListId: number, options?: RequestOptions): Promise<ClearListEnvelopeData> {
    return apiClient.get<ClearListEnvelopeData>('courier/ClearListEnvelope', {
        clearListId,
    }, options);
}

export const courierApi = {
    searchActiveCouriers,
    searchActiveCouriersExtended,
    getExactCourierByCode,
    getTimeZoneOptions,
    getAvailableCourierLocations,
    getClearListEnvelope,
    getAllFleetOptions,
};

export default courierApi;
