import React from 'react';
import {Box, Button, CloseButton, Group, Loader, Paper, Text, Textarea, TextInput} from '@mantine/core';
import {Search, SearchX, Square, SquareCheckBig, Send, UserSearch} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import {type MessageContactOption, type RecentConversation} from './types';
import {EMPTY_GLYPH_SIZE} from './messagingUtils';
import {ContactListItem} from './ContactListItem';
import {EmptyState} from './MessagingStates';

interface NewChatViewProps {
    searchTerm: string;
    searchResults: MessageContactOption[];
    isSearching: boolean;
    recentConversations: RecentConversation[];
    isMultiSelectMode: boolean;
    selectedContacts: MessageContactOption[];
    newMessage: string;
    isSending: boolean;
    onSearch: (term: string) => void;
    onClearSearch: () => void;
    onToggleMultiSelect: () => void;
    onToggleContactSelection: (contact: MessageContactOption | RecentConversation) => void;
    onStartConversation: (contact: MessageContactOption | RecentConversation) => void;
    onClearSelectedContacts: () => void;
    onMessageChange: (value: string) => void;
    onSendMultiMessage: () => void;
    isContactSelected: (contact: MessageContactOption | RecentConversation) => boolean;
}

export function NewChatView({
                         searchTerm,
                         searchResults,
                         isSearching,
                         recentConversations,
                         isMultiSelectMode,
                         selectedContacts,
                         newMessage,
                         isSending,
                         onSearch,
                         onClearSearch,
                         onToggleMultiSelect,
                         onToggleContactSelection,
                         onStartConversation,
                         onClearSelectedContacts,
                         onMessageChange,
                         onSendMultiMessage,
                         isContactSelected,
                     }: NewChatViewProps) {
    /** The uppercase label above each group of results. */
    const groupLabel = (text: string) => (
        <Text fz="xs" fw={600} c="dimmed" px={16} tt="uppercase" style={{letterSpacing: 0.5}}>
            {text}
        </Text>
    );

    return (
        <Box
            component="section"
            style={{display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0, overflow: 'hidden'}}
        >
            {/* Multi-select Header */}
            {isMultiSelectMode && (
                <Group
                    justify="space-between"
                    p={12}
                    bg="var(--mantine-primary-color-light)"
                    style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
                >
                    <Text fw={500}>{selectedContacts.length} selected</Text>
                    <Group gap={8}>
                        <Button
                            size="xs"
                            variant="subtle"
                            onClick={onClearSelectedContacts}
                            disabled={selectedContacts.length === 0}
                        >
                            Clear
                        </Button>
                        <Button size="xs" variant="subtle" color="red" onClick={onToggleMultiSelect}>
                            Cancel
                        </Button>
                    </Group>
                </Group>
            )}

            {/* Search Section */}
            <Group
                gap={12}
                p={16}
                wrap="nowrap"
                bg="var(--mantine-color-gray-0)"
                style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
            >
                <TextInput
                    size="sm"
                    radius="xl"
                    style={{flex: 1}}
                    placeholder="Search by name or ID…"
                    aria-label="Search by name or ID"
                    value={searchTerm}
                    onChange={(e) => onSearch(e.currentTarget.value)}
                    leftSection={<Icon lucide={Search} size={16}/>}
                    rightSection={searchTerm
                        ? <CloseButton size="sm" aria-label="Clear search" onClick={onClearSearch}/>
                        : null}
                />
                <Button
                    size="sm"
                    variant={isMultiSelectMode ? 'filled' : 'default'}
                    onClick={onToggleMultiSelect}
                    aria-pressed={isMultiSelectMode}
                    leftSection={<Icon lucide={isMultiSelectMode ? SquareCheckBig : Square} size={16}/>}
                >
                    Multi
                </Button>
            </Group>

            {/* Loading */}
            {isSearching && (
                <Group justify="center" gap={12} p={24}>
                    <Loader size={24} aria-label="Searching"/>
                    <Text c="dimmed">Searching…</Text>
                </Group>
            )}

            {/* Results */}
            <Box style={{flex: 1, overflow: 'auto'}}>
                {/* Recent Conversations */}
                {!searchTerm && recentConversations.length > 0 && (
                    <Box py={16}>
                        {groupLabel('Recent')}
                        <Box component="ul" m={0} p={0} style={{listStyle: 'none'}}>
                            {recentConversations.map((conv) => (
                                <ContactListItem
                                    key={`${conv.otherPartyId}-${conv.otherPartyType}`}
                                    contact={conv}
                                    isMultiSelectMode={isMultiSelectMode}
                                    isSelected={isContactSelected(conv)}
                                    onSelect={() => isMultiSelectMode
                                        ? onToggleContactSelection(conv)
                                        : onStartConversation(conv)
                                    }
                                    onToggleSelection={() => onToggleContactSelection(conv)}
                                />
                            ))}
                        </Box>
                    </Box>
                )}

                {/* Search Results */}
                {searchTerm && searchResults.length > 0 && (
                    <Box py={16}>
                        {groupLabel(`Results (${searchResults.length})`)}
                        <Box component="ul" m={0} p={0} style={{listStyle: 'none'}}>
                            {searchResults.map((contact) => (
                                <ContactListItem
                                    key={contact.id}
                                    contact={contact}
                                    isMultiSelectMode={isMultiSelectMode}
                                    isSelected={isContactSelected(contact)}
                                    onSelect={() => isMultiSelectMode
                                        ? onToggleContactSelection(contact)
                                        : onStartConversation(contact)
                                    }
                                    onToggleSelection={() => onToggleContactSelection(contact)}
                                    highlightTerm={searchTerm}
                                />
                            ))}
                        </Box>
                    </Box>
                )}

                {/* No Results */}
                {searchTerm && !isSearching && searchResults.length === 0 && (
                    <EmptyState
                        icon={<Icon lucide={SearchX} size={EMPTY_GLYPH_SIZE}/>}
                        message={`No results for "${searchTerm}"`}
                    />
                )}

                {/* Empty State */}
                {!searchTerm && recentConversations.length === 0 && (
                    <EmptyState
                        icon={<Icon lucide={UserSearch} size={EMPTY_GLYPH_SIZE}/>}
                        message="Search to start a conversation"
                    />
                )}

                {/* Multi-select Compose */}
                {isMultiSelectMode && selectedContacts.length > 0 && (
                    <Paper m={16} p={16} radius="md" bg="var(--mantine-color-gray-1)">
                        <Text fw={500} mb={12}>
                            Send to {selectedContacts.length} contact{selectedContacts.length !== 1 ? 's' : ''}
                        </Text>
                        <Textarea
                            rows={3}
                            mb={12}
                            placeholder="Type your message…"
                            aria-label="Message to selected contacts"
                            value={newMessage}
                            onChange={(e) => onMessageChange(e.currentTarget.value)}
                        />
                        <Group justify="flex-end">
                            <Button
                                leftSection={<Icon lucide={Send} size={16}/>}
                                loading={isSending}
                                onClick={onSendMultiMessage}
                                disabled={!newMessage.trim() || isSending}
                            >
                                Send
                            </Button>
                        </Group>
                    </Paper>
                )}
            </Box>
        </Box>
    );
}
