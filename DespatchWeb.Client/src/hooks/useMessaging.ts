/**
 * Messaging Hooks
 *
 * Custom React hooks for managing messaging state and operations.
 */

import {useCallback, useEffect, useRef, useState} from 'react';
import {useIsMutating, useMutation, useQuery, useQueryClient} from '@tanstack/react-query';
import {
    type ChatMessage,
    type ConversationKey,
    DEFAULT_QUICK_RESPONSES,
    type MessageContactOption,
    OtherMessagePartyType,
    type QuickResponse,
    type RecentConversation
} from "../components/dialogs/messaging-dialog/types";
import messagingApi from "../api/messagingApi";
import {errorMessageOf} from "../utils/errorMessage";

export const conversationsQueryKey = ['messages', 'conversations'] as const;
export const CONVERSATIONS_REFRESH_MS = 20_000;
/** Shorter than the client-wide 30s so a stuck load turns into an error with Retry sooner. */
export const CONVERSATIONS_TIMEOUT_MS = 20_000;
export const SLOW_LOAD_HINT_MS = 8_000;
const archiveMutationKey = ['messages', 'archive'] as const;

/**
 * Polls pause while an archive/unarchive is in flight: a poll that reads the server before the write commits would
 * put the rows the user just moved back into their old list.
 */
function useConversationsPollMs(enabled: boolean) {
    const archiving = useIsMutating({mutationKey: archiveMutationKey}) > 0;
    return enabled && !archiving ? CONVERSATIONS_REFRESH_MS : false;
}

/**
 * The conversation list, fetched and polled only while the message center is open.
 * Closing it aborts an in-flight load; reopening shows the cached list while it refreshes.
 */
export function useConversations(open: boolean) {
    const queryClient = useQueryClient();
    const refetchInterval = useConversationsPollMs(open);
    const query = useQuery({
        queryKey: conversationsQueryKey,
        queryFn: ({signal}) => messagingApi.getRecentList({signal, timeout: CONVERSATIONS_TIMEOUT_MS}),
        enabled: open,
        refetchInterval,
        staleTime: 0,
        // The panel offers Retry; silent retries would only hold the spinner up longer.
        retry: false,
    });

    useEffect(() => {
        if (!open) void queryClient.cancelQueries({queryKey: conversationsQueryKey});
    }, [open, queryClient]);

    const isLoading = query.isPending && query.isFetching;
    const [isSlow, setIsSlow] = useState(false);
    useEffect(() => {
        if (!isLoading) {
            setIsSlow(false);
            return;
        }
        const timer = setTimeout(() => setIsSlow(true), SLOW_LOAD_HINT_MS);
        return () => clearTimeout(timer);
    }, [isLoading]);

    const {refetch} = query;
    // Joins an in-flight poll rather than cancelling it and starting over.
    const refresh = useCallback(() => refetch({cancelRefetch: false}), [refetch]);

    const setConversations = useCallback(async (
        update: (previous: RecentConversation[]) => RecentConversation[],
    ) => {
        // An in-flight poll would otherwise land afterwards and overwrite the local change.
        await queryClient.cancelQueries({queryKey: conversationsQueryKey});
        queryClient.setQueryData<RecentConversation[]>(conversationsQueryKey, previous => update(previous ?? []));
    }, [queryClient]);

    const updateConversation = useCallback((
        otherPartyId: number,
        otherPartyType: OtherMessagePartyType,
        updates: Partial<RecentConversation>
    ) => setConversations(previous => previous.map(conv =>
        conv.otherPartyId === otherPartyId && conv.otherPartyType === otherPartyType
            ? {...conv, ...updates}
            : conv
    )), [setConversations]);

    const addConversation = useCallback((conversation: RecentConversation) => setConversations(previous =>
        previous.some(c =>
            c.otherPartyId === conversation.otherPartyId && c.otherPartyType === conversation.otherPartyType)
            ? previous
            : [conversation, ...previous]
    ), [setConversations]);

    return {
        conversations: query.data ?? EMPTY_CONVERSATIONS,
        isLoading,
        isSlow,
        isRefreshing: query.isFetching,
        error: query.isError && query.data === undefined ? errorMessageOf(query.error, 'Failed to load conversations') : null,
        refresh,
        updateConversation,
        addConversation,
    };
}

const EMPTY_CONVERSATIONS: RecentConversation[] = [];

export const archivedConversationsQueryKey = ['messages', 'archived-conversations'] as const;

/** The archived list, fetched only while it is on screen. */
export function useArchivedConversations(enabled: boolean) {
    const queryClient = useQueryClient();
    // Polled like the main list so a conversation that gets a new message leaves this view.
    const refetchInterval = useConversationsPollMs(enabled);
    const query = useQuery({
        queryKey: archivedConversationsQueryKey,
        queryFn: ({signal}) => messagingApi.getArchivedList({signal, timeout: CONVERSATIONS_TIMEOUT_MS}),
        enabled,
        refetchInterval,
        staleTime: 0,
        retry: false,
    });

    useEffect(() => {
        if (!enabled) void queryClient.cancelQueries({queryKey: archivedConversationsQueryKey});
    }, [enabled, queryClient]);

    const {refetch} = query;
    const refresh = useCallback(() => refetch({cancelRefetch: false}), [refetch]);

    return {
        conversations: query.data ?? EMPTY_CONVERSATIONS,
        isLoading: query.isPending && query.isFetching,
        isRefreshing: query.isFetching,
        error: query.isError && query.data === undefined
            ? errorMessageOf(query.error, 'Failed to load archived conversations')
            : null,
        refresh,
    };
}

const sameConversation = (a: ConversationKey, b: ConversationKey) =>
    a.otherPartyId === b.otherPartyId && a.otherPartyType === b.otherPartyType;

/**
 * Archive / unarchive with the rows leaving their list straight away. Both lists are refetched afterwards
 * rather than restored from a snapshot, so an archive and its Undo can overlap without clobbering each other.
 */
export function useConversationArchive() {
    const queryClient = useQueryClient();

    const run = useCallback(async <T, >(
        fromKey: readonly string[],
        keys: ConversationKey[],
        call: () => Promise<T>,
    ): Promise<T> => {
        await queryClient.cancelQueries({queryKey: fromKey, exact: true});
        queryClient.setQueryData<RecentConversation[]>(fromKey, previous =>
            previous?.filter(conv => !keys.some(key => sameConversation(key, conv))));
        try {
            return await call();
        } finally {
            void queryClient.invalidateQueries({queryKey: conversationsQueryKey, exact: true});
            void queryClient.invalidateQueries({queryKey: archivedConversationsQueryKey, exact: true});
        }
    }, [queryClient]);

    const {mutateAsync: archive} = useMutation({
        mutationKey: archiveMutationKey,
        mutationFn: (keys: ConversationKey[]) =>
            run(conversationsQueryKey, keys, () => messagingApi.archiveConversations(keys)),
    });

    const {mutateAsync: unarchive} = useMutation({
        mutationKey: archiveMutationKey,
        mutationFn: (keys: ConversationKey[]) =>
            run(archivedConversationsQueryKey, keys, () => messagingApi.unarchiveConversations(keys)),
    });

    return {archive, unarchive};
}

/**
 * Hook for managing messages in a conversation
 */
export function useMessages(currentStaffId: number) {
    const [messages, setMessages] = useState<ChatMessage[]>([]);
    const [isLoading, setIsLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);
    // Only the newest load may write: switching conversations while an earlier load
    // (or a silent poll) is in flight must not land the old conversation's messages.
    const latestLoadRef = useRef(0);

    const loadMessages = useCallback(async (
        otherPartyId: number,
        otherPartyType: OtherMessagePartyType,
        silent = false
    ) => {
        const loadId = ++latestLoadRef.current;
        if (!silent) setIsLoading(true);
        setError(null);

        try {
            const data = await messagingApi.getMessages(otherPartyId, otherPartyType, currentStaffId);
            if (loadId !== latestLoadRef.current) return;
            // Sort by time, tie-breaking on messageId (received order) so a
            // re-fetch can never re-shuffle messages that share a timestamp.
            const sorted = [...data].sort((a, b) => {
                const diff = new Date(a.messageTime).getTime() - new Date(b.messageTime).getTime();
                return diff !== 0 ? diff : a.messageId - b.messageId;
            });
            // Unconfirmed local bubbles are not on the server yet; keep them so a poll
            // doesn't wipe a 'sending' message or a 'failed' one awaiting Retry.
            setMessages(prev => [
                ...sorted,
                ...prev.filter(m => m.status === 'sending' || m.status === 'failed'),
            ]);
        } catch (err: unknown) {
            if (loadId !== latestLoadRef.current) return;
            console.error('Failed to load messages:', err);
            if (!silent) setError(errorMessageOf(err, 'Failed to load messages'));
        } finally {
            if (loadId === latestLoadRef.current) setIsLoading(false);
        }
    }, [currentStaffId]);

    const addOptimisticMessage = useCallback((message: ChatMessage) => {
        setMessages(prev => [...prev, message]);
    }, []);

    const updateMessage = useCallback((messageId: number, updates: Partial<ChatMessage>) => {
        setMessages(prev => prev.map(m =>
            m.messageId === messageId ? {...m, ...updates} : m
        ));
    }, []);

    const clearMessages = useCallback(() => {
        latestLoadRef.current++;
        setMessages([]);
        setIsLoading(false);
    }, []);

    return {
        messages,
        isLoading,
        error,
        loadMessages,
        addOptimisticMessage,
        updateMessage,
        clearMessages,
    };
}

/**
 * Hook for managing quick responses
 */
export function useQuickResponses() {
    const [quickResponses, setQuickResponses] = useState<QuickResponse[]>(DEFAULT_QUICK_RESPONSES);
    const [isLoading, setIsLoading] = useState(false);

    const loadQuickResponses = useCallback(async () => {
        setIsLoading(true);
        try {
            const savedResponses = await messagingApi.getQuickResponses();
            // Combine saved responses with defaults, saved first
            setQuickResponses([...savedResponses, ...DEFAULT_QUICK_RESPONSES]);
        } catch (err) {
            console.error('Failed to load quick responses:', err);
            // Fallback to defaults on error
            setQuickResponses([...DEFAULT_QUICK_RESPONSES]);
        } finally {
            setIsLoading(false);
        }
    }, []);

    const addQuickResponse = useCallback(async (text: string): Promise<boolean> => {
        try {
            const newId = await messagingApi.addQuickResponse({ message: text });
            const newResponse: QuickResponse = { id: newId, text };
            setQuickResponses(prev => [newResponse, ...prev]);
            return true;
        } catch (err) {
            console.error('Failed to add quick response:', err);
            return false;
        }
    }, []);

    const deleteQuickResponse = useCallback(async (id: number): Promise<boolean> => {
        // Don't allow deleting default responses (negative IDs)
        if (id < 0) return false;

        try {
            await messagingApi.deleteQuickResponse(id);
            setQuickResponses(prev => prev.filter(r => r.id !== id));
            return true;
        } catch (err) {
            console.error('Failed to delete quick response:', err);
            return false;
        }
    }, []);

    return {
        quickResponses,
        isLoading,
        loadQuickResponses,
        addQuickResponse,
        deleteQuickResponse,
    };
}

/**
 * Hook for contact search
 */
export function useContactSearch() {
    const [searchTerm, setSearchTerm] = useState('');
    const [results, setResults] = useState<MessageContactOption[]>([]);
    const [isSearching, setIsSearching] = useState(false);
    const searchTimeoutRef = useRef<NodeJS.Timeout | null>(null);
    // Debouncing only orders the requests' start; a slower earlier search could still land last.
    const latestSearchRef = useRef(0);

    const search = useCallback(async (term: string) => {
        // Clear previous timeout
        if (searchTimeoutRef.current) {
            clearTimeout(searchTimeoutRef.current);
        }
        const searchId = ++latestSearchRef.current;

        setSearchTerm(term);

        if (!term.trim()) {
            setResults([]);
            setIsSearching(false);
            return;
        }

        // Debounce search
        searchTimeoutRef.current = setTimeout(async () => {
            setIsSearching(true);
            try {
                const data = await messagingApi.getMessageContactOptions(term);
                if (searchId === latestSearchRef.current) setResults(data);
            } catch (err) {
                console.error('Search failed:', err);
                if (searchId === latestSearchRef.current) setResults([]);
            } finally {
                if (searchId === latestSearchRef.current) setIsSearching(false);
            }
        }, 300);
    }, []);

    const clearSearch = useCallback(() => {
        if (searchTimeoutRef.current) {
            clearTimeout(searchTimeoutRef.current);
        }
        latestSearchRef.current++;
        setSearchTerm('');
        setResults([]);
        setIsSearching(false);
    }, []);

    // Cleanup on unmount
    useEffect(() => {
        return () => {
            if (searchTimeoutRef.current) {
                clearTimeout(searchTimeoutRef.current);
            }
        };
    }, []);

    return {
        searchTerm,
        results,
        isSearching,
        search,
        clearSearch,
    };
}

/**
 * Hook for auto-refresh functionality
 */
export function useAutoRefresh(
    callback: () => Promise<void>,
    intervalMs: number,
    enabled: boolean = true
) {
    const savedCallback = useRef(callback);
    const intervalRef = useRef<NodeJS.Timeout | null>(null);

    // Remember the latest callback
    useEffect(() => {
        savedCallback.current = callback;
    }, [callback]);

    // Set up the interval
    useEffect(() => {
        if (!enabled) {
            if (intervalRef.current) {
                clearInterval(intervalRef.current);
                intervalRef.current = null;
            }
            return;
        }

        intervalRef.current = setInterval(() => {
            savedCallback.current();
        }, intervalMs);

        return () => {
            if (intervalRef.current) {
                clearInterval(intervalRef.current);
            }
        };
    }, [intervalMs, enabled]);

    // Manual trigger
    const trigger = useCallback(async () => {
        await savedCallback.current();
    }, []);

    return { trigger };
}
