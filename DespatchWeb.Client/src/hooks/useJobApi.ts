/**
 * React Query Hooks for Job API
 *
 * Query hooks for job-related data fetching.
 * For mutations (void, update), use jobApi directly - simpler and no caching benefit.
 */

import {useQuery} from '@tanstack/react-query';
import {queryKeys} from '../api';
import {jobApi} from '../api/jobApi';
import {getSpeedColours} from '../api/jobDetailApi';
import type {ISpeedColour} from '../types/interfaces/job.interface';
import {type RelatedJobDto, type Suggestion} from '../types';

/**
 * Hook to load related jobs for multi-select void operation
 *
 * @param jobId - The job ID to get related jobs for
 * @param isArchived - Whether the job is archived
 * @param options - Additional options
 * @returns Query result with related jobs, loading state, and error
 *
 * @example
 * ```tsx
 * const { data: relatedJobs, isLoading } = useRelatedJobs(jobId, isArchived, {
 *   enabled: showRelatedJobs
 * });
 * ```
 */
export function useRelatedJobs(
    jobId: number,
    isArchived: boolean,
    options?: {
        enabled?: boolean;
    }
) {
    return useQuery<RelatedJobDto[], Error>({
        queryKey: queryKeys.jobs.related(jobId, isArchived),
        queryFn: ({signal}) => jobApi.getRelatedJobsMultiSelectList(jobId, isArchived, false, {signal}),
        enabled: (options?.enabled ?? true) && jobId > 0,
    });
}

/**
 * Hook to search for active clients
 */
export function useClientSearch(
    searchText: string,
    options?: { enabled?: boolean }
) {
    return useQuery<Suggestion[], Error>({
        queryKey: queryKeys.clients.search(searchText),
        queryFn: ({signal}) => jobApi.searchActiveClients(searchText, {signal}),
        enabled: searchText.length >= 3 && (options?.enabled ?? true),
    });
}

/**
 * Hook to load available vehicle sizes
 */
export function useVehicleSizes(options?: { enabled?: boolean }) {
    return useQuery<Suggestion[], Error>({
        queryKey: queryKeys.vehicles.all,
        queryFn: ({signal}) => jobApi.getVehicleSizes({signal}),
        enabled: options?.enabled ?? true,
        staleTime: 5 * 60 * 1000,
        gcTime: 30 * 60 * 1000,
    });
}

/**
 * Speed → Dispatch row colour map. Only speeds a tenant has coloured are present.
 * Speeds change rarely, so it is cached for the session.
 */
export function useSpeedColours() {
    return useQuery<ISpeedColour[], Error, Record<number, string>>({
        queryKey: queryKeys.jobs.speedColours,
        queryFn: ({signal}) => getSpeedColours({signal}),
        select: (rows) => Object.fromEntries(rows.map((r) => [r.speedId, r.colour])),
        staleTime: 30 * 60 * 1000,
        gcTime: 60 * 60 * 1000,
    });
}
