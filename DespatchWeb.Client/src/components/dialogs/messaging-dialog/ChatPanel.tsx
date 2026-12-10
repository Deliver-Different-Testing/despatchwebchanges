import React from 'react';
import {ActionIcon, Avatar, Box, Button, CloseButton, Group, Loader, Paper, Select, Stack, Text, Textarea} from '@mantine/core';
import {MessageCircle, MessageSquare, RefreshCw, Send, Zap} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import styles from './MessagingDialog.module.css';
import {type ChatMessage, MessageDeliveryType, OtherMessagePartyType, type QuickResponse, type RecentConversation} from './types';
import {AiDraftButton} from '../../common/ai-draft-button/mantine/AiDraftButton';
import {EMPTY_GLYPH_SIZE, formatDateSeparator, generateInitials, isSameDay, withinGroupingWindow} from './messagingUtils';
import {MessageBubble} from './MessageBubble';
import {EmptyState} from './MessagingStates';

interface ChatPanelProps {
    selectedConversation: RecentConversation | null;
    messages: ChatMessage[];
    isMessagesLoading: boolean;
    newMessage: string;
    messageDeliveryType: MessageDeliveryType;
    isSending: boolean;
    showQuickResponses: boolean;
    quickResponses: QuickResponse[];
    onMessageChange: (value: string) => void;
    onDeliveryTypeChange: (value: MessageDeliveryType) => void;
    onSendMessage: () => void;
    onKeyPress: (e: React.KeyboardEvent) => void;
    onRefreshMessages: () => void;
    onToggleQuickResponses: () => void;
    onSelectQuickResponse: (response: QuickResponse) => void;
    messagesEndRef: React.RefObject<HTMLDivElement | null>;
    messagesContainerRef: React.RefObject<HTMLDivElement | null>;
    onMessagesScroll: () => void;
    onRetryMessage: (message: ChatMessage) => void;
    onDraft: () => void;
    isDrafting: boolean;
}

export function ChatPanel({
                       selectedConversation,
                       messages,
                       isMessagesLoading,
                       newMessage,
                       messageDeliveryType,
                       isSending,
                       showQuickResponses,
                       quickResponses,
                       onMessageChange,
                       onDeliveryTypeChange,
                       onSendMessage,
                       onKeyPress,
                       onRefreshMessages,
                       onToggleQuickResponses,
                       onSelectQuickResponse,
                       messagesEndRef,
                       messagesContainerRef,
                       onMessagesScroll,
                       onRetryMessage,
                       onDraft,
                       isDrafting,
                   }: ChatPanelProps) {
    if (!selectedConversation) {
        return (
            <Stack flex={1} align="center" justify="center" gap={16}>
                <Box c="dimmed" opacity={0.5}>
                    <Icon lucide={MessageCircle} size={64}/>
                </Box>
                <Text c="dimmed">Select a conversation or start a new one</Text>
            </Stack>
        );
    }

    return (
        <Box style={{flex: 1, display: 'flex', flexDirection: 'column', minWidth: 0}}>
            {/* Chat Header */}
            <Group
                gap={12}
                p={12}
                wrap="nowrap"
                style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
            >
                <Avatar color="brand" radius="xl">{selectedConversation.otherPartyInitials}</Avatar>
                <Box style={{flex: 1, minWidth: 0}}>
                    <Text fz="md" fw={500} truncate>{selectedConversation.otherPartyName}</Text>
                    <Text fz="xs" c="dimmed" tt="capitalize">
                        {selectedConversation.otherPartyType === OtherMessagePartyType.Courier ? 'Courier' : 'Staff'}
                        {' · '}{selectedConversation.otherPartyStatus}
                    </Text>
                </Box>
                <ActionIcon
                    variant="subtle"
                    color="gray"
                    onClick={onRefreshMessages}
                    disabled={isMessagesLoading}
                    aria-label="Refresh messages"
                >
                    <Icon lucide={RefreshCw} className={isMessagesLoading ? styles.spinning : undefined}/>
                </ActionIcon>
            </Group>

            {/* Messages Area */}
            <Box
                ref={messagesContainerRef}
                onScroll={onMessagesScroll}
                role="log"
                aria-live="polite"
                aria-label="Messages"
                p={16}
                bg="var(--mantine-color-gray-1)"
                style={{flex: 1, overflow: 'auto', display: 'flex', flexDirection: 'column'}}
            >
                {isMessagesLoading && messages.length === 0 ? (
                    <Group justify="center" p={32}>
                        <Loader size={32} aria-label="Loading messages"/>
                    </Group>
                ) : messages.length === 0 ? (
                    <EmptyState
                        icon={<Icon lucide={MessageSquare} size={EMPTY_GLYPH_SIZE}/>}
                        message="Start the conversation"
                    />
                ) : (
                    <>
                        {messages.map((msg, index) => {
                            const prevMsg = index > 0 ? messages[index - 1] : null;
                            const nextMsg = index < messages.length - 1 ? messages[index + 1] : null;
                            const showDateSeparator = !prevMsg ||
                                !isSameDay(prevMsg.messageTime, msg.messageTime);
                            // A run ends when the next message is from the other
                            // party, on a different day, or far enough apart in time
                            // to read as a separate burst.
                            const isLastInGroup = !nextMsg ||
                                nextMsg.isSender !== msg.isSender ||
                                !isSameDay(nextMsg.messageTime, msg.messageTime) ||
                                !withinGroupingWindow(msg.messageTime, nextMsg.messageTime);

                            return (
                                <React.Fragment key={msg.messageId}>
                                    {showDateSeparator && (
                                        <Paper
                                            withBorder
                                            radius="md"
                                            px={16}
                                            py={4}
                                            my={16}
                                            style={{alignSelf: 'center'}}
                                        >
                                            <Text fz="xs" c="dimmed">{formatDateSeparator(msg.messageTime)}</Text>
                                        </Paper>
                                    )}
                                    <MessageBubble
                                        message={msg}
                                        isLastInGroup={isLastInGroup}
                                        onRetry={onRetryMessage}
                                        avatarInitials={selectedConversation.otherPartyInitials || generateInitials(selectedConversation.otherPartyName)}
                                    />
                                </React.Fragment>
                            );
                        })}
                        <div ref={messagesEndRef}/>
                    </>
                )}
            </Box>

            {/* Quick Responses Panel */}
            {showQuickResponses && (
                <Box
                    p={12}
                    bg="var(--mantine-color-gray-0)"
                    style={{borderTop: '1px solid var(--mantine-color-default-border)'}}
                >
                    <Group justify="space-between" mb={8}>
                        <Text fz="xs" fw={500} c="dimmed" tt="uppercase">Quick responses</Text>
                        <CloseButton size="sm" aria-label="Hide quick responses" onClick={onToggleQuickResponses}/>
                    </Group>
                    <Group gap={8}>
                        {quickResponses.map((response) => (
                            <Button
                                key={response.id}
                                size="compact-sm"
                                variant="default"
                                radius="xl"
                                onClick={() => onSelectQuickResponse(response)}
                            >
                                {response.text}
                            </Button>
                        ))}
                    </Group>
                </Box>
            )}

            {/* Message Input */}
            <Group
                gap={8}
                p={12}
                align="flex-end"
                wrap="nowrap"
                style={{borderTop: '1px solid var(--mantine-color-default-border)'}}
            >
                <ActionIcon
                    variant="subtle"
                    color="gray"
                    size="lg"
                    onClick={onToggleQuickResponses}
                    aria-label="Quick responses"
                >
                    <Icon lucide={Zap}/>
                </ActionIcon>
                <Textarea
                    style={{flex: 1}}
                    radius="xl"
                    autosize
                    maxRows={4}
                    placeholder="Type a message…"
                    aria-label="Type a message"
                    value={newMessage}
                    onChange={(e) => onMessageChange(e.currentTarget.value)}
                    onKeyDown={onKeyPress}
                />
                <AiDraftButton onClick={onDraft} isDrafting={isDrafting} />
                {selectedConversation.otherPartyType === OtherMessagePartyType.Courier && (
                    <Select
                        size="sm"
                        w={92}
                        aria-label="Delivery method"
                        allowDeselect={false}
                        comboboxProps={{keepMounted: false}}
                        /* The delivery type is a numeric enum and Select speaks
                           strings, so the id round-trips through String/Number. */
                        value={String(messageDeliveryType)}
                        onChange={(value) => value && onDeliveryTypeChange(Number(value) as MessageDeliveryType)}
                        data={[
                            {value: String(MessageDeliveryType.App), label: 'App'},
                            {value: String(MessageDeliveryType.Sms), label: 'SMS'},
                            {value: String(MessageDeliveryType.SmartDelivery), label: 'Smart'},
                        ]}
                    />
                )}
                <ActionIcon
                    size="lg"
                    onClick={onSendMessage}
                    disabled={!newMessage.trim() || isSending}
                    aria-label="Send message"
                    loading={isSending}
                >
                    <Icon lucide={Send}/>
                </ActionIcon>
            </Group>
        </Box>
    );
}
