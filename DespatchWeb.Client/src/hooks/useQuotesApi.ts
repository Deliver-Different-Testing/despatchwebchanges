import {keepPreviousData, useQuery} from '@tanstack/react-query';
import {queryKeys} from '../api';
import {quotesApi} from '../api/quotesApi';
import type {QuoteDetail, QuoteRow} from '../types/quotes';

export function useQuotesList(showExpired: boolean, search: string) {
    return useQuery<QuoteRow[], Error>({
        queryKey: queryKeys.quotes.list(showExpired, search),
        queryFn: () => quotesApi.list({showExpired, search: search || undefined}),
        placeholderData: keepPreviousData,
    });
}

export function useQuoteDetail(jobId: number | null) {
    return useQuery<QuoteDetail, Error>({
        queryKey: queryKeys.quotes.detail(jobId ?? 0),
        queryFn: () => quotesApi.get(jobId!),
        enabled: jobId != null,
    });
}
