import React from 'react';
import {ActionIcon, Box, CloseButton, Text, ThemeIcon, Title} from '@mantine/core';
import {ArrowLeft, MessageCircle} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import {headerChipProps, headerChromeStyle, headerOnColor} from '../shared/mantine';

interface DialogHeaderProps {
    title: string;
    subtitle?: string;
    showBackButton?: boolean;
    onBack?: () => void;
    onClose: () => void;
}

/**
 * The drawer's own header bar. Not the shared `<DialogHeader>`: this one swaps
 * its leading chip for a Back button, which that component has no slot for.
 * Built from the same style helpers, so the bar itself stays in step.
 */
export function DialogHeader({title, subtitle, showBackButton, onBack, onClose}: DialogHeaderProps) {
    return (
        <Box style={{...headerChromeStyle(), gap: 'var(--mantine-spacing-sm)', flexShrink: 0}}>
            {showBackButton ? (
                <ActionIcon
                    variant="subtle"
                    aria-label="Back"
                    onClick={onBack}
                    c={headerOnColor()}
                >
                    <Icon lucide={ArrowLeft}/>
                </ActionIcon>
            ) : (
                <ThemeIcon {...headerChipProps('primary', 36)}>
                    <Icon lucide={MessageCircle}/>
                </ThemeIcon>
            )}
            <Box style={{flex: 1}}>
                <Title order={5} fw={600}>{title}</Title>
                {subtitle && <Text fz="sm" opacity={0.85} mt={2}>{subtitle}</Text>}
            </Box>
            <CloseButton
                aria-label="Close message center"
                onClick={onClose}
                c={headerOnColor()}
            />
        </Box>
    );
}
