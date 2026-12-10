import React from 'react';
import {Box, Button, Stack, Text, Title} from '@mantine/core';
import {CircleAlert, RefreshCw} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';

interface EmptyStateProps {
    icon: React.ReactNode;
    message: string;
    action?: React.ReactNode;
}

export function EmptyState({icon, message, action}: EmptyStateProps) {
    return (
        <Stack flex={1} align="center" justify="center" gap={16} p={40}>
            <Box c="dimmed" opacity={0.5}>{icon}</Box>
            <Text c="dimmed">{message}</Text>
            {action}
        </Stack>
    );
}

interface ErrorStateProps {
    message: string;
    onRetry: () => void;
}

export function ErrorState({message, onRetry}: ErrorStateProps) {
    return (
        <Stack flex={1} align="center" justify="center" gap={16} p={40}>
            <Box c="var(--mantine-color-error)">
                <Icon lucide={CircleAlert} size={64}/>
            </Box>
            <Title order={5}>Couldn't load messages</Title>
            <Text c="dimmed">{message}</Text>
            <Button leftSection={<Icon lucide={RefreshCw} size={16}/>} onClick={onRetry}>
                Retry
            </Button>
        </Stack>
    );
}
