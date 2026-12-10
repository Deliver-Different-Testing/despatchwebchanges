import React, {useCallback, useEffect, useRef, useState} from 'react';
import {Box, Drawer} from '@mantine/core';

import {type ChatMessage, type ConversationKey, type MessageContactOption, MessageDeliveryType, type MessagingDialogProps, OtherMessagePartyType, type QuickResponse, type RecentConversation, type SendMessageRequest, type SendMultipleMessageRequest} from './types';
import {messagingApi} from '../../../api/messagingApi';
import {dayjs} from '../../../utils/dateUtils';
import {useAiDraft} from '../../../hooks/useAiDraft';
import {draftCourierMessage} from '../../../api/aiAssistantApi';
import {useArchivedConversations, useAutoRefresh, useContactSearch, useConversationArchive, useConversations, useMessages, useQuickResponses} from '../../../hooks/useMessaging';
import {errorMessageOf} from '../../../utils/errorMessage';
import {conversationCount, normalizeContact, generateInitials, isNearBottom} from './messagingUtils';
import {DialogHeader} from './MessagingDialogHeader';
import {ConversationsPanel} from './ConversationsPanel';
import {ChatPanel} from './ChatPanel';
import {NewChatView} from './NewChatView';
import {ErrorState} from './MessagingStates';

export {isNearBottom} from './messagingUtils';

export const MessagingDialog: React.FC<MessagingDialogProps> = ({
                                                                    open,
                                                                    onClose,
                                                                    showToast,
                                                                    currentStaffId,
                                                                }) => {
    const messagesEndRef = useRef<HTMLDivElement>(null);
    const messagesContainerRef = useRef<HTMLDivElement>(null);
    // Whether the user is parked at (or near) the bottom of the thread. When
    // they've scrolled up to read history we must NOT yank them back down on
    // the 10s auto-refresh — only follow new messages they're already tracking.
    const isNearBottomRef = useRef(true);
    const prevConversationKeyRef = useRef<string | null>(null);

    const [selectedConversation, setSelectedConversation] = useState<RecentConversation | null>(null);
    const [showNewChatView, setShowNewChatView] = useState(false);
    const [newMessage, setNewMessage] = useState('');
    const [messageDeliveryType, setMessageDeliveryType] = useState<MessageDeliveryType>(MessageDeliveryType.SmartDelivery);
    const [isSending, setIsSending] = useState(false);
    const [showQuickResponses, setShowQuickResponses] = useState(false);
    const [isMultiSelectMode, setIsMultiSelectMode] = useState(false);
    const [selectedContacts, setSelectedContacts] = useState<MessageContactOption[]>([]);

    const {
        conversations,
        isLoading: isConversationsLoading,
        isSlow: isConversationsSlow,
        isRefreshing: isConversationsRefreshing,
        error: conversationsError,
        refresh: refreshConversations,
        updateConversation,
        addConversation,
    } = useConversations(open);

    const [showArchived, setShowArchived] = useState(false);
    // Reopening the message center starts on the main list, where new messages are.
    useEffect(() => {
        if (!open) setShowArchived(false);
    }, [open]);
    const archived = useArchivedConversations(open && showArchived);
    const {archive, unarchive} = useConversationArchive();

    const {
        messages,
        isLoading: isMessagesLoading,
        loadMessages,
        addOptimisticMessage,
        updateMessage,
        clearMessages,
    } = useMessages(currentStaffId);

    const {
        quickResponses,
        loadQuickResponses,
    } = useQuickResponses();

    const {
        searchTerm,
        results: searchResults,
        isSearching,
        search,
        clearSearch,
    } = useContactSearch();

    useEffect(() => {
        if (open) {
            void loadQuickResponses();
        }
    }, [open, loadQuickResponses]);

    // A failed refresh keeps the list on screen, so say so rather than swapping in the error state.
    const handleRefreshConversations = useCallback(async () => {
        const result = await refreshConversations();
        if (result.isError && result.data !== undefined) {
            showToast(`Couldn't refresh conversations. ${result.error.message}`, 'error');
        }
    }, [refreshConversations, showToast]);

    const handleRefreshArchived = useCallback(async () => {
        const result = await archived.refresh();
        if (result.isError && result.data !== undefined) {
            showToast(`Couldn't refresh archived conversations. ${result.error.message}`, 'error');
        }
    }, [archived.refresh, showToast]);

    // Sending un-archives the conversation server-side. It may be in neither cached list (updateConversation only
    // patches the main one), so refetch both rather than leave it missing until the next poll.
    const refreshAfterUnarchivingSend = useCallback(() => {
        if (!showArchived) return;
        void archived.refresh();
        void refreshConversations();
    }, [showArchived, archived.refresh, refreshConversations]);

    // Auto-refresh messages every 10 seconds when a conversation is selected
    useAutoRefresh(
        useCallback(async () => {
            if (selectedConversation) {
                await loadMessages(
                    selectedConversation.otherPartyId,
                    selectedConversation.otherPartyType,
                    true
                );
            }
        }, [selectedConversation, loadMessages]),
        10000,
        open && !!selectedConversation
    );

    const handleMessagesScroll = useCallback(() => {
        const el = messagesContainerRef.current;
        if (el) {
            isNearBottomRef.current = isNearBottom(el);
        }
    }, []);

    // Follow the conversation as messages change, but respect the reader:
    // jump to the bottom when switching conversations, and on new messages only
    // when the user is already near the bottom or just sent the latest message.
    useEffect(() => {
        const conversationKey = selectedConversation
            ? `${selectedConversation.otherPartyType}-${selectedConversation.otherPartyId}`
            : null;
        const conversationChanged = conversationKey !== prevConversationKeyRef.current;
        prevConversationKeyRef.current = conversationKey;

        if (!messagesEndRef.current) return;

        const lastMessageIsOwn = messages[messages.length - 1]?.isSender;

        if (conversationChanged) {
            messagesEndRef.current.scrollIntoView({behavior: 'auto'});
            isNearBottomRef.current = true;
        } else if (isNearBottomRef.current || lastMessageIsOwn) {
            messagesEndRef.current.scrollIntoView({behavior: 'smooth'});
        }
    }, [messages, selectedConversation]);

    const handleSelectConversation = async (conversation: RecentConversation) => {
        if (
            selectedConversation?.otherPartyId === conversation.otherPartyId &&
            selectedConversation?.otherPartyType === conversation.otherPartyType
        ) {
            return;
        }

        setSelectedConversation(conversation);
        clearMessages();
        await loadMessages(conversation.otherPartyId, conversation.otherPartyType);

        // Mark messages as read
        if (conversation.unreadCount > 0) {
            try {
                await messagingApi.markMessagesAsRead(conversation.otherPartyId, conversation.otherPartyType);
                updateConversation(conversation.otherPartyId, conversation.otherPartyType, {unreadCount: 0});
            } catch (err) {
                console.error('Failed to mark messages as read:', err);
            }
        }
    };

    // Core send used by both the composer and the failed-message retry. The
    // bubble appears immediately as 'sending', then resolves to 'sent' or
    // 'failed' so the user can see progress and retry in place.
    const sendMessageContent = useCallback(async (content: string, retryMessageId?: number) => {
        if (!selectedConversation) return;

        const tempId = retryMessageId ?? -Date.now();
        const data: SendMessageRequest = {
            sendToCourierId: selectedConversation.otherPartyType === OtherMessagePartyType.Courier
                ? selectedConversation.otherPartyId : undefined,
            sendToStaffId: selectedConversation.otherPartyType === OtherMessagePartyType.Staff
                ? selectedConversation.otherPartyId : undefined,
            message: content,
            messageType: messageDeliveryType,
        };

        if (retryMessageId !== undefined) {
            updateMessage(tempId, {status: 'sending'});
        } else {
            addOptimisticMessage({
                messageId: tempId,
                sendFromStaffId: currentStaffId,
                sendToCourierId: data.sendToCourierId,
                sendToStaffId: data.sendToStaffId,
                message: content,
                messageTime: dayjs().format('YYYY-MM-DDTHH:mm:ss'),
                read: false,
                sent: false,
                isSender: true,
                status: 'sending',
            });
        }

        try {
            await messagingApi.sendMessage(data);
            updateMessage(tempId, {status: 'sent', sent: true});
            updateConversation(
                selectedConversation.otherPartyId,
                selectedConversation.otherPartyType,
                {
                    lastMessage: content,
                    lastMessageTime: dayjs().format('YYYY-MM-DDTHH:mm:ss'),
                }
            );
            showToast('Message sent', 'success');
            refreshAfterUnarchivingSend();
        } catch (err) {
            console.error('Failed to send message:', err);
            updateMessage(tempId, {status: 'failed'});
            showToast("Couldn't send message. Check your connection and try again.", 'error');
        }
    }, [selectedConversation, messageDeliveryType, currentStaffId, addOptimisticMessage, updateMessage, updateConversation, showToast, refreshAfterUnarchivingSend]);

    const handleSendMessage = async () => {
        const content = newMessage.trim();
        if (!content || !selectedConversation || isSending) return;

        setIsSending(true);
        setNewMessage('');
        try {
            await sendMessageContent(content);
        } finally {
            setIsSending(false);
        }
    };

    const handleRetryMessage = useCallback((message: ChatMessage) => {
        void sendMessageContent(message.message, message.messageId);
    }, [sendMessageContent]);

    const handleSendMultiMessage = async () => {
        if (!newMessage.trim() || selectedContacts.length === 0 || isSending) return;

        const messageContent = newMessage.trim();
        setIsSending(true);

        try {
            const courierIds = selectedContacts
                .filter(c => c.otherMessagePartyType === OtherMessagePartyType.Courier)
                .map(c => c.recordId);

            const staffIds = selectedContacts
                .filter(c => c.otherMessagePartyType === OtherMessagePartyType.Staff)
                .map(c => c.recordId);

            const data: SendMultipleMessageRequest = {
                sendToCourierIds: courierIds.length > 0 ? courierIds : undefined,
                sendToStaffIds: staffIds.length > 0 ? staffIds : undefined,
                message: messageContent,
                messageType: messageDeliveryType,
            };

            await messagingApi.sendMultiMessage(data);

            setNewMessage('');
            setSelectedContacts([]);
            setIsMultiSelectMode(false);
            setShowNewChatView(false);

            showToast(`Message sent to ${courierIds.length + staffIds.length} contacts`, 'success');
            refreshAfterUnarchivingSend();
        } catch (err) {
            console.error('Failed to send multi message:', err);
            showToast("Couldn't send message to all contacts. Check your connection and try again.", 'error');
        } finally {
            setIsSending(false);
        }
    };

    const handleKeyPress = async (e: React.KeyboardEvent) => {
        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            await handleSendMessage();
        }
    };

    const handleShowNewChat = () => {
        setShowNewChatView(true);
        clearSearch();
    };

    const handleBackToMessaging = () => {
        setShowNewChatView(false);
        setSelectedContacts([]);
        setIsMultiSelectMode(false);
        clearSearch();
    };

    const handleStartConversationWith = async (contact: MessageContactOption | RecentConversation) => {
        const normalizedContact = normalizeContact(contact);
        const otherPartyId = normalizedContact.recordId;
        const otherPartyName = normalizedContact.name || 'Unknown';
        const otherPartyType = normalizedContact.otherMessagePartyType || OtherMessagePartyType.Courier;

        // Check if conversation already exists
        const existing = conversations.find(
            c => c.otherPartyId === otherPartyId && c.otherPartyType === otherPartyType
        );

        if (existing) {
            await handleSelectConversation(existing);
        } else {
            const newConversation: RecentConversation = {
                otherPartyId,
                otherPartyType,
                otherPartyName,
                otherPartyInitials: generateInitials(otherPartyName),
                otherPartyStatus: normalizedContact.status || 'offline',
                unreadCount: 0,
                lastMessage: '',
                lastMessageTime: dayjs().format('YYYY-MM-DDTHH:mm:ss'),
            };

            addConversation(newConversation);
            await handleSelectConversation(newConversation);
        }

        handleBackToMessaging();
    };

    const handleToggleContactSelection = (contact: MessageContactOption | RecentConversation) => {
        const normalizedContact = normalizeContact(contact);

        const index = selectedContacts.findIndex(
            c => c.recordId === normalizedContact.recordId &&
                c.otherMessagePartyType === normalizedContact.otherMessagePartyType
        );

        if (index > -1) {
            setSelectedContacts(selectedContacts.filter((_, i) => i !== index));
        } else {
            setSelectedContacts([...selectedContacts, normalizedContact]);
        }
    };

    const isContactSelected = (contact: MessageContactOption | RecentConversation): boolean => {
        const normalizedContact = normalizeContact(contact);
        return selectedContacts.some(
            c => c.recordId === normalizedContact.recordId &&
                c.otherMessagePartyType === normalizedContact.otherMessagePartyType
        );
    };

    const handleSelectQuickResponse = (response: QuickResponse) => {
        setNewMessage(response.text);
        setShowQuickResponses(false);
    };

    const {runDraft: runMessageDraft, isDrafting: isMessageDrafting} = useAiDraft();

    const handleDraftMessage = async () => {
        if (!selectedConversation) {
            return;
        }
        const recentMessages = messages
            .slice(-8)
            .map((m) => `${m.isSender ? 'Me' : selectedConversation.otherPartyName}: ${m.message}`);
        const result = await runMessageDraft((signal) =>
            draftCourierMessage(
                {
                    recipientName: selectedConversation.otherPartyName,
                    recipientType: selectedConversation.otherPartyType,
                    messageType: messageDeliveryType,
                    seed: newMessage,
                    recentMessages,
                },
                {signal},
            ),
        );
        if (result) {
            setNewMessage(result.draft);
        }
    };

    const handleMarkConversationRead = useCallback(async (conv: RecentConversation) => {
        try {
            await messagingApi.markMessagesAsRead(conv.otherPartyId, conv.otherPartyType);
            updateConversation(conv.otherPartyId, conv.otherPartyType, {unreadCount: 0});
        } catch (err) {
            console.error('Failed to mark conversation as read:', err);
        }
    }, [updateConversation]);

    const handleUnarchive = useCallback(async (keys: ConversationKey[], undoing = false) => {
        try {
            await unarchive(keys);
            if (!undoing) {
                showToast(`Moved ${conversationCount(keys.length)} back to your list`, 'success');
            }
            return true;
        } catch (err) {
            showToast(errorMessageOf(err, undoing ? "Couldn't undo the archive" : "Couldn't unarchive conversations"), 'error');
            return false;
        }
    }, [unarchive, showToast]);

    const handleArchive = useCallback(async (keys: ConversationKey[]) => {
        try {
            const archivedKeys = await archive(keys);
            const skipped = keys.length - archivedKeys.length;
            if (archivedKeys.length === 0) {
                showToast('Nothing archived: those conversations have new messages.', 'warning');
                return true;
            }
            const undo = {label: 'Undo', onClick: () => void handleUnarchive(archivedKeys, true)};
            showToast(skipped === 0
                ? `Archived ${conversationCount(archivedKeys.length)}`
                : `Archived ${archivedKeys.length} of ${keys.length}: ${skipped} ${skipped === 1 ? 'has' : 'have'} new messages`,
            'success', undo);
            return true;
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't archive conversations"), 'error');
            return false;
        }
    }, [archive, handleUnarchive, showToast]);

    const getTotalUnreadCount = (): number => {
        return conversations.reduce((total, conv) => total + conv.unreadCount, 0);
    };

    const recentForNewChat = conversations
        .filter(c => c.lastMessageTime)
        .sort((a, b) => dayjs(b.lastMessageTime).valueOf() - dayjs(a.lastMessageTime).valueOf())
        .slice(0, 5);

    const renderContent = () => {
        // Show New Chat View
        if (showNewChatView) {
            return (
                <>
                    <DialogHeader
                        title="New conversation"
                        showBackButton
                        onBack={handleBackToMessaging}
                        onClose={onClose}
                    />
                    <NewChatView
                        searchTerm={searchTerm}
                        searchResults={searchResults}
                        isSearching={isSearching}
                        recentConversations={recentForNewChat}
                        isMultiSelectMode={isMultiSelectMode}
                        selectedContacts={selectedContacts}
                        newMessage={newMessage}
                        isSending={isSending}
                        onSearch={search}
                        onClearSearch={clearSearch}
                        onToggleMultiSelect={() => {
                            setIsMultiSelectMode(!isMultiSelectMode);
                            setSelectedContacts([]);
                        }}
                        onToggleContactSelection={handleToggleContactSelection}
                        onStartConversation={handleStartConversationWith}
                        onClearSelectedContacts={() => setSelectedContacts([])}
                        onMessageChange={(value) => setNewMessage(value)}
                        onSendMultiMessage={handleSendMultiMessage}
                        isContactSelected={isContactSelected}
                    />
                </>
            );
        }

        // Show Main Messaging View
        return (
            <>
                <DialogHeader
                    title="Message center"
                    subtitle="Send and receive messages"
                    onClose={onClose}
                />
                <Box component="section" style={{display: 'flex', flex: 1, overflow: 'hidden'}}>
                    {conversationsError && !showArchived ? (
                        <ErrorState
                            message={conversationsError}
                            onRetry={() => void refreshConversations()}
                        />
                    ) : (
                        <Box style={{display: 'flex', flex: 1, minHeight: 0}}>
                            {/* Conversations Panel */}
                            <ConversationsPanel
                                conversations={showArchived ? archived.conversations : conversations}
                                selectedConversation={selectedConversation}
                                isLoading={showArchived ? archived.isLoading : isConversationsLoading}
                                isSlow={!showArchived && isConversationsSlow}
                                isRefreshing={showArchived ? archived.isRefreshing : isConversationsRefreshing}
                                archivedError={showArchived ? archived.error : null}
                                totalUnreadCount={getTotalUnreadCount()}
                                showArchived={showArchived}
                                onShowArchivedChange={setShowArchived}
                                onSelectConversation={handleSelectConversation}
                                onRefresh={showArchived ? handleRefreshArchived : handleRefreshConversations}
                                onNewChat={handleShowNewChat}
                                onMarkRead={handleMarkConversationRead}
                                onArchive={handleArchive}
                                onUnarchive={handleUnarchive}
                            />

                            {/* Chat Panel */}
                            <ChatPanel
                                selectedConversation={selectedConversation}
                                messages={messages}
                                isMessagesLoading={isMessagesLoading}
                                newMessage={newMessage}
                                messageDeliveryType={messageDeliveryType}
                                isSending={isSending}
                                showQuickResponses={showQuickResponses}
                                quickResponses={quickResponses}
                                onMessageChange={(value) => setNewMessage(value)}
                                onDeliveryTypeChange={(value) => setMessageDeliveryType(value)}
                                onSendMessage={handleSendMessage}
                                onKeyPress={handleKeyPress}
                                onRefreshMessages={() => selectedConversation && loadMessages(
                                    selectedConversation.otherPartyId,
                                    selectedConversation.otherPartyType
                                )}
                                onToggleQuickResponses={() => setShowQuickResponses(!showQuickResponses)}
                                onSelectQuickResponse={handleSelectQuickResponse}
                                messagesEndRef={messagesEndRef}
                                messagesContainerRef={messagesContainerRef}
                                onMessagesScroll={handleMessagesScroll}
                                onRetryMessage={handleRetryMessage}
                                onDraft={handleDraftMessage}
                                isDrafting={isMessageDrafting}
                            />
                        </Box>
                    )}
                </Box>
            </>
        );
    };

    return (
        <Drawer
            opened={open}
            onClose={onClose}
            position="right"
            withCloseButton={false}
            padding={0}
            size={1000}
            /*
              * The Message Center is a working surface, not a quick confirm, so an
              * outside click must not throw away what is being typed. MUI needed a
              * reason check inside onClose to say this; Mantine says it as a prop.
              */
            closeOnClickOutside={false}
            overlayProps={{'data-testid': 'messaging-overlay'} as React.ComponentProps<typeof Drawer>['overlayProps']}
            styles={{
                content: {display: 'flex', flexDirection: 'column', overflow: 'hidden'},
                body: {display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0},
            }}
        >
            {renderContent()}
        </Drawer>
    );
};

export default MessagingDialog;
