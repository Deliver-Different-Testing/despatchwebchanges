import React from 'react';
import {Avatar, Box, Button, Group, Text} from '@mantine/core';
import {Check, CheckCheck, CircleAlert, Clock} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import {type ChatMessage} from './types';
import {MESSAGE_BODY_STYLE, formatMessageTime} from './messagingUtils';

interface MessageBubbleProps {
    message: ChatMessage;
    // False when another message from the same party follows shortly after —
    // consecutive messages are grouped: only the last keeps its tail and timestamp.
    isLastInGroup?: boolean;
    onRetry?: (message: ChatMessage) => void;
    // Other party's initials, shown beside the last bubble of a received run.
    avatarInitials?: string;
}

export function MessageBubble({message, isLastInGroup = true, onRetry, avatarInitials}: MessageBubbleProps) {
    const isSent = message.isSender;
    const isFailed = message.status === 'failed';
    const isSending = message.status === 'sending';
    // Tail (the 4px corner) only on the last bubble of a run; grouped bubbles
    // stay fully rounded so the run reads as a single block.
    const borderRadius = isLastInGroup
        ? (isSent ? '16px 16px 4px 16px' : '16px 16px 16px 4px')
        : '16px';
    // Timestamp only on the last bubble of a run; ticks stay per-message since
    // read/sent status is meaningful for each individual message.
    const showMeta = isSent || isLastInGroup;

    /** Timestamp and delivery ticks, right-aligned under the message. */
    const meta = (children: React.ReactNode) => (
        <Group gap={4} mt={4} justify="flex-end" wrap="nowrap">{children}</Group>
    );

    return (
        <Group
            gap={8}
            align="flex-end"
            wrap="nowrap"
            justify={isSent ? 'flex-end' : 'flex-start'}
            mb={isLastInGroup ? 8 : 2}
        >
            {!isSent && (
                isLastInGroup
                    ? (
                        <Avatar color="brand" radius="xl" size={28} style={{flexShrink: 0, fontSize: 12}}>
                            {avatarInitials}
                        </Avatar>
                    )
                    : <Box w={28} style={{flexShrink: 0}}/>
            )}
            <Box
                px={16}
                py={8}
                style={{
                    maxWidth: '70%',
                    borderRadius,
                    /* The filled brand is too light to carry white text, so a sent
                       bubble uses the darker brand step — the same reason the MUI
                       version reached past primary.main for primary.dark. */
                    background: isSent
                        ? 'var(--mantine-color-brand-8)'
                        : 'var(--mantine-color-body)',
                    color: isSent ? 'var(--mantine-color-white)' : undefined,
                    border: isSent ? 'none' : '1px solid var(--mantine-color-default-border)',
                }}
            >
                <Text fz="sm" style={MESSAGE_BODY_STYLE}>{message.message}</Text>
                {isFailed ? meta(
                    <>
                        <Box c="light-dark(var(--mantine-color-red-5), var(--mantine-color-red-5))" style={{display: 'flex'}}>
                            <Icon lucide={CircleAlert} size={14} aria-label="Failed to send"/>
                        </Box>
                        <Text fz="xs">Failed</Text>
                        <Button
                            variant="transparent"
                            size="compact-xs"
                            c="inherit"
                            onClick={() => onRetry?.(message)}
                            aria-label="Retry sending message"
                            style={{textDecoration: 'underline'}}
                        >
                            Retry
                        </Button>
                    </>
                ) : showMeta && meta(
                    <>
                        {isLastInGroup && (
                            <Text fz="xs" opacity={isSent ? 0.8 : 0.6}>
                                {formatMessageTime(message.messageTime)}
                            </Text>
                        )}
                        {isSent && isSending && (
                            <Icon lucide={Clock} size={14} aria-label="Sending" style={{opacity: 0.8}}/>
                        )}
                        {isSent && !isSending && message.read && (
                            <Icon lucide={CheckCheck} size={14} aria-label="Read" style={{opacity: 0.8}}/>
                        )}
                        {isSent && !isSending && !message.read && message.sent && (
                            <Icon lucide={Check} size={14} aria-label="Sent" style={{opacity: 0.8}}/>
                        )}
                    </>
                )}
            </Box>
        </Group>
    );
}
