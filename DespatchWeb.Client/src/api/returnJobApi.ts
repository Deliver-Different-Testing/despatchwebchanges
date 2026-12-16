import {apiClient} from './client';
import type {RequestOptions} from './requestOptions';
import type {ReturnJobDraft, ReturnJobRequest, ReturnJobResult} from '../types/returnJob';

export function getReturnDraft(jobId: number, options?: RequestOptions): Promise<ReturnJobDraft> {
    return apiClient.get<ReturnJobDraft>(`/api/jobs/${jobId}/return-draft`, undefined, options);
}

export function bookReturn(jobId: number, request: ReturnJobRequest): Promise<ReturnJobResult> {
    return apiClient.post<ReturnJobResult>(`/api/jobs/${jobId}/return`, request);
}

export const returnJobApi = {getReturnDraft, bookReturn};
