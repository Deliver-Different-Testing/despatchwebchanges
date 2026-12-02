import {apiClient} from './client';
import type {RequestOptions} from './requestOptions';
import type {LinkedStop} from '../types/linkedStop';

export async function getLinkedStops(
    jobId: number,
    isArchived: boolean,
    options?: RequestOptions
): Promise<LinkedStop[]> {
    const stops = await apiClient.get<LinkedStop[]>('job/GetLinkedStops', {jobId, isArchived}, options);
    return stops ?? [];
}

export const linkedStopsApi = {getLinkedStops};
