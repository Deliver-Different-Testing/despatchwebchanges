import React, {useEffect, useMemo, useState} from 'react';
import {ActionIcon, Avatar, Badge, Box, Button, Checkbox, Chip, CloseButton, Group, Indicator, Loader, Stack, Text, TextInput} from '@mantine/core';
import {Archive, ArchiveRestore, CheckCheck, CircleAlert, ListChecks, MessageCirclePlus, MessageSquare, RefreshCw, Search, SearchX} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import styles from './MessagingDialog.module.css';
import {type ConversationKey, type RecentConversation} from './types';
import {EMPTY_GLYPH_SIZE, conversationKey, formatLastMessageTime, generateInitials, getStatusColor} from './messagingUtils';
import {EmptyState} from './MessagingStates';

interface ConversationsPanelProps {
    conversations: RecentConversation[];
    selectedConversation: RecentConversation | null;
    isLoading: boolean;
    isSlow: boolean;
    isRefreshing: boolean;
    archivedError: string | null;
    totalUnreadCount: number;
    showArchived: boolean;
    onShowArchivedChange: (showArchived: boolean) => void;
    onSelectConversation: (conv: RecentConversation) => void;
    onRefresh: () => void;
    onNewChat: () => void;
    onMarkRead: (conv: RecentConversation) => void;
    /** Resolves false when the request failed, so the selection is kept for a retry. */
    onArchive: (keys: ConversationKey[]) => Promise<boolean>;
    onUnarchive: (keys: ConversationKey[]) => Promise<boolean>;
}

export function ConversationsPanel({
                                conversations,
                                selectedConversation,
                                isLoading,
                                isSlow,
                                isRefreshing,
                                archivedError,
                                totalUnreadCount,
                                showArchived,
                                onShowArchivedChange,
                                onSelectConversation,
                                onRefresh,
                                onNewChat,
                                onMarkRead,
                                onArchive,
                                onUnarchive,
                            }: ConversationsPanelProps) {
    const [filterText, setFilterText] = useState('');
    const [unreadOnly, setUnreadOnly] = useState(false);
    const [isSelecting, setIsSelecting] = useState(false);
    const [selectedKeys, setSelectedKeys] = useState<ReadonlySet<string>>(new Set());
    const [isApplying, setIsApplying] = useState(false);

    const filteredConversations = useMemo(() => {
        const term = filterText.trim().toLowerCase();
        return conversations.filter((conv) => {
            if (unreadOnly && !showArchived && conv.unreadCount === 0) return false;
            return !(term && !conv.otherPartyName.toLowerCase().includes(term));
        });
    }, [conversations, filterText, unreadOnly, showArchived]);

    // A selection only ever covers what is on screen, so changing the filter or view starts it again.
    useEffect(() => {
        setSelectedKeys(new Set());
    }, [filterText, unreadOnly, showArchived]);

    // Unread conversations can't be archived (archived ones are always read), and nor can a new chat that has no
    // messages yet: the server has nothing to archive.
    const isSelectable = (conv: RecentConversation) =>
        showArchived || (conv.unreadCount === 0 && !!conv.lastMessage);
    const selectable = filteredConversations.filter(isSelectable);
    const selected = selectable.filter((conv) => selectedKeys.has(conversationKey(conv)));
    const hasUnreadRows = !showArchived && filteredConversations.some((conv) => conv.unreadCount > 0);

    const toggleSelected = (conv: RecentConversation) => setSelectedKeys((previous) => {
        const next = new Set(previous);
        const key = conversationKey(conv);
        if (!next.delete(key)) next.add(key);
        return next;
    });

    const toggleAll = () => setSelectedKeys(selected.length === selectable.length
        ? new Set()
        : new Set(selectable.map(conversationKey)));

    const stopSelecting = () => {
        setIsSelecting(false);
        setSelectedKeys(new Set());
    };

    const applyToSelected = async () => {
        const keys = selected.map(({otherPartyId, otherPartyType}) => ({otherPartyId, otherPartyType}));
        setIsApplying(true);
        try {
            if (await (showArchived ? onUnarchive(keys) : onArchive(keys))) {
                setSelectedKeys(new Set());
            }
        } finally {
            setIsApplying(false);
        }
    };

    return (
        <Box
            w={320}
            bg="var(--mantine-color-gray-0)"
            style={{
                display: 'flex',
                flexDirection: 'column',
                borderRight: '1px solid var(--mantine-color-default-border)',
            }}
        >
            {/* Panel Header */}
            <Group
                gap={8}
                p={12}
                wrap="nowrap"
                bg="var(--mantine-color-body)"
                style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
            >
                <Text fz="md" fw={600}>Conversations</Text>
                {totalUnreadCount > 0 && (
                    <Badge color="red" size="sm" circle>{totalUnreadCount}</Badge>
                )}
                <Box style={{flex: 1}}/>
                {(conversations.length > 0 || isSelecting) && (
                    <ActionIcon
                        variant={isSelecting ? 'light' : 'subtle'}
                        color="gray"
                        onClick={() => (isSelecting ? stopSelecting() : setIsSelecting(true))}
                        aria-label="Select conversations"
                        aria-pressed={isSelecting}
                    >
                        <Icon lucide={ListChecks}/>
                    </ActionIcon>
                )}
                <ActionIcon
                    variant="subtle"
                    color="gray"
                    onClick={onRefresh}
                    aria-label="Refresh conversations"
                >
                    <Icon lucide={RefreshCw} className={isRefreshing ? styles.spinning : undefined}/>
                </ActionIcon>
                <ActionIcon variant="subtle" onClick={onNewChat} aria-label="New conversation">
                    <Icon lucide={MessageCirclePlus}/>
                </ActionIcon>
            </Group>

            {/* Filter row: kept in the archived view, even when it's empty, so the way back stays on screen */}
            {(conversations.length > 0 || showArchived) && (
                <Group
                    gap={8}
                    px={12}
                    py={8}
                    wrap="nowrap"
                    bg="var(--mantine-color-body)"
                    style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
                >
                    <TextInput
                        size="sm"
                        radius="xl"
                        style={{flex: 1}}
                        placeholder="Filter conversations"
                        aria-label="Filter conversations"
                        value={filterText}
                        onChange={(e) => setFilterText(e.currentTarget.value)}
                        leftSection={<Icon lucide={Search} size={16}/>}
                        rightSection={filterText
                            ? <CloseButton size="sm" aria-label="Clear filter" onClick={() => setFilterText('')}/>
                            : null}
                    />
                    {/* A real toggle: Chip reports aria-checked, where the MUI Chip
                        was a clickable label wearing a hand-set aria-pressed. */}
                    {!showArchived && (
                        <Chip
                            size="sm"
                            checked={unreadOnly}
                            onChange={() => setUnreadOnly((v) => !v)}
                        >
                            Unread
                        </Chip>
                    )}
                    <Chip
                        size="sm"
                        checked={showArchived}
                        onChange={() => onShowArchivedChange(!showArchived)}
                    >
                        Archived
                    </Chip>
                </Group>
            )}

            {/* Selection bar */}
            {isSelecting && filteredConversations.length > 0 && (
                <Stack
                    gap={4}
                    px={12}
                    py={8}
                    bg="var(--mantine-color-body)"
                    style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
                >
                    <Group gap={8} wrap="nowrap">
                        <Checkbox
                            size="sm"
                            label="Select all"
                            checked={selectable.length > 0 && selected.length === selectable.length}
                            indeterminate={selected.length > 0 && selected.length < selectable.length}
                            disabled={selectable.length === 0}
                            onChange={toggleAll}
                        />
                        <Text fz="xs" c="dimmed" aria-live="polite" style={{flex: 1}}>
                            {selected.length} selected
                        </Text>
                        <Button
                            size="xs"
                            leftSection={<Icon lucide={showArchived ? ArchiveRestore : Archive} size={14}/>}
                            disabled={selected.length === 0}
                            loading={isApplying}
                            onClick={() => void applyToSelected()}
                        >
                            {showArchived ? 'Unarchive' : 'Archive'}
                        </Button>
                        <CloseButton size="sm" aria-label="Stop selecting" onClick={stopSelecting}/>
                    </Group>
                    {hasUnreadRows && (
                        <Text fz="xs" c="dimmed">Unread conversations can't be archived. Read them first.</Text>
                    )}
                </Stack>
            )}

            {/* Loading indicator */}
            {isLoading && conversations.length === 0 && (
                <Stack align="center" gap={12} p={32}>
                    <Loader size={32} aria-label="Loading conversations"/>
                    {isSlow && (
                        <Text role="status" fz="sm" c="dimmed" ta="center">
                            Still loading conversations…
                        </Text>
                    )}
                </Stack>
            )}

            {/* Conversations List */}
            {filteredConversations.length > 0 && (
                <Box component="ul" m={0} p={0} style={{flex: 1, overflow: 'auto', listStyle: 'none'}}>
                    {filteredConversations.map((conv) => {
                        const isSelected = selectedConversation?.otherPartyId === conv.otherPartyId
                            && selectedConversation?.otherPartyType === conv.otherPartyType;
                        const canSelect = isSelectable(conv);
                        const activate = () => {
                            if (!isSelecting) onSelectConversation(conv);
                            else if (canSelect) toggleSelected(conv);
                        };
                        return (
                            <Box
                                component="li"
                                key={conversationKey(conv)}
                                className={styles.conversationRow}
                                onClick={activate}
                                // Outside selection mode the row opens the chat, so it must be keyboard-reachable;
                                // in selection mode the checkbox is the control.
                                role={isSelecting ? undefined : 'button'}
                                tabIndex={isSelecting ? undefined : 0}
                                aria-current={isSelected || undefined}
                                onKeyDown={isSelecting ? undefined : (e: React.KeyboardEvent) => {
                                    if (e.target === e.currentTarget && (e.key === 'Enter' || e.key === ' ')) {
                                        e.preventDefault();
                                        activate();
                                    }
                                }}
                                px={12}
                                py={8}
                                bg={isSelected ? 'var(--mantine-color-gray-1)' : undefined}
                                style={{
                                    cursor: 'pointer',
                                    display: 'flex',
                                    alignItems: 'center',
                                    gap: 12,
                                    borderLeft: `3px solid ${isSelected ? 'var(--mantine-primary-color-filled)' : 'transparent'}`,
                                }}
                            >
                                {isSelecting && (
                                    <Checkbox
                                        size="sm"
                                        aria-label={canSelect
                                            ? `Select conversation with ${conv.otherPartyName}`
                                            : conv.unreadCount > 0
                                                ? `Conversation with ${conv.otherPartyName} has unread messages`
                                                : `Conversation with ${conv.otherPartyName} has no messages yet`}
                                        checked={selectedKeys.has(conversationKey(conv))}
                                        disabled={!canSelect}
                                        onClick={(e) => e.stopPropagation()}
                                        onChange={() => toggleSelected(conv)}
                                    />
                                )}
                                <Indicator
                                    size={10}
                                    offset={4}
                                    position="bottom-end"
                                    withBorder
                                    color={getStatusColor(conv.otherPartyStatus)}
                                >
                                    <Avatar color="brand" radius="xl">
                                        {conv.otherPartyInitials || generateInitials(conv.otherPartyName)}
                                    </Avatar>
                                </Indicator>

                                <Box style={{flex: 1, minWidth: 0}}>
                                    <Group justify="space-between" align="baseline" wrap="nowrap" gap={8}>
                                        <Text fz="sm" fw={500} truncate maw={140}>{conv.otherPartyName}</Text>
                                        <Text fz="xs" c="dimmed">{formatLastMessageTime(conv.lastMessageTime)}</Text>
                                    </Group>
                                    <Group gap={8} wrap="nowrap">
                                        <Text fz="xs" c="dimmed" truncate style={{flex: 1}}>
                                            {conv.lastMessage ? (
                                                <>
                                                    <Text component="span" fz="xs" fw={500}>
                                                        {conv.unreadCount > 0 ? `${conv.otherPartyName}: ` : 'You: '}
                                                    </Text>
                                                    {conv.lastMessage.substring(0, 40)}
                                                    {conv.lastMessage.length > 40 ? '…' : ''}
                                                </>
                                            ) : null}
                                        </Text>
                                        {conv.unreadCount > 0 && (
                                            <Badge color="red" size="sm">
                                                {conv.unreadCount > 99 ? '99+' : conv.unreadCount}
                                            </Badge>
                                        )}
                                    </Group>
                                </Box>

                                {conv.unreadCount > 0 && !isSelecting && (
                                    <ActionIcon
                                        className={styles.markRead}
                                        variant="subtle"
                                        color="gray"
                                        size="sm"
                                        aria-label={`Mark conversation with ${conv.otherPartyName} as read`}
                                        onClick={(e) => {
                                            e.stopPropagation();
                                            onMarkRead(conv);
                                        }}
                                    >
                                        <Icon lucide={CheckCheck} size={16}/>
                                    </ActionIcon>
                                )}
                            </Box>
                        );
                    })}
                </Box>
            )}

            {showArchived && archivedError && (
                <EmptyState
                    icon={<Icon lucide={CircleAlert} size={EMPTY_GLYPH_SIZE}/>}
                    message={archivedError}
                    action={<Button variant="subtle" onClick={onRefresh}>Retry</Button>}
                />
            )}

            {showArchived && !archivedError && !isLoading && conversations.length === 0 && (
                <EmptyState
                    icon={<Icon lucide={Archive} size={EMPTY_GLYPH_SIZE}/>}
                    message="No archived conversations"
                    action={
                        <Button variant="subtle" onClick={() => onShowArchivedChange(false)}>
                            Back to conversations
                        </Button>
                    }
                />
            )}

            {/* Empty State */}
            {!showArchived && !isLoading && conversations.length === 0 && (
                <EmptyState
                    icon={<Icon lucide={MessageSquare} size={EMPTY_GLYPH_SIZE}/>}
                    message="No conversations yet"
                    action={
                        // The filter row (and its Archived chip) is hidden while the list is empty, so this keeps
                        // archived conversations reachable once everything has been archived.
                        <Group gap={8} justify="center">
                            <Button
                                leftSection={<Icon lucide={MessageCirclePlus} size={16}/>}
                                onClick={onNewChat}
                            >
                                Start conversation
                            </Button>
                            <Button variant="subtle" onClick={() => onShowArchivedChange(true)}>
                                View archived
                            </Button>
                        </Group>
                    }
                />
            )}

            {/* No conversations match the current filter */}
            {!isLoading && conversations.length > 0 && filteredConversations.length === 0 && (
                <EmptyState
                    icon={<Icon lucide={SearchX} size={EMPTY_GLYPH_SIZE}/>}
                    message={unreadOnly && !filterText.trim()
                        ? 'No unread conversations'
                        : 'No conversations match your search.'}
                    action={
                        <Button
                            variant="subtle"
                            onClick={() => {
                                setFilterText('');
                                setUnreadOnly(false);
                            }}
                        >
                            Clear filters
                        </Button>
                    }
                />
            )}
        </Box>
    );
}
