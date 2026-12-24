import {apiClient} from './client';
import type {QuoteAcceptRequest, QuoteAddressCheck, QuoteDetail, QuoteListRequest, QuoteResult, QuoteRow} from '../types/quotes';

export const quotesApi = {
    list: (request: QuoteListRequest): Promise<QuoteRow[]> =>
        apiClient.post<QuoteRow[]>('quote/List', request),
    get: (jobId: number): Promise<QuoteDetail> =>
        apiClient.get<QuoteDetail>('quote/Get', {jobId}),
    accept: (request: QuoteAcceptRequest): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/Accept', request),
    voidQuote: (jobId: number): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/Void', {jobId}),
    unvoid: (jobId: number): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/Unvoid', {jobId}),
    addressCompleted: (jobId: number, repriceDone: boolean): Promise<QuoteAddressCheck> =>
        apiClient.post<QuoteAddressCheck>('quote/AddressCompleted', {jobId, repriceDone}),
    email: (jobId: number, to: string[]): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/Email', {jobId, to}),
    addCustomCharge: (jobId: number, description: string, amount: number): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/AddCustomCharge', {jobId, description, amount}),
    removeCustomCharge: (jobId: number, pricingBreakdownId: number): Promise<QuoteResult> =>
        apiClient.post<QuoteResult>('quote/RemoveCustomCharge', {jobId, pricingBreakdownId}),
};
