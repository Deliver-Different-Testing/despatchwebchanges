import React from 'react';
import {Avatar, Box, Checkbox, Text} from '@mantine/core';
import {type MessageContactOption, OtherMessagePartyType, type RecentConversation} from './types';
import {HighlightedText} from '../../common/highlighted-text/HighlightedText';
import {generateInitials, getStatusColor} from './messagingUtils';

interface ContactListItemProps {
    contact: MessageContactOption | RecentConversation;
    isMultiSelectMode: boolean;
    isSelected: boolean;
    onSelect: () => void;
    onToggleSelection: () => void;
    highlightTerm?: string;
}

export function ContactListItem({
                             contact,
                             isMultiSelectMode,
                             isSelected,
                             onSelect,
                             onToggleSelection,
                             highlightTerm,
                         }: ContactListItemProps) {
    const name = 'otherPartyName' in contact ? contact.otherPartyName : contact.name;
    const initials = 'otherPartyInitials' in contact ? contact.otherPartyInitials : generateInitials(name);
    const type = 'otherPartyType' in contact ? contact.otherPartyType : contact.otherMessagePartyType;
    const status = 'otherPartyStatus' in contact ? contact.otherPartyStatus : contact.status;

    return (
        <Box
            component="li"
            onClick={onSelect}
            px={16}
            py={8}
            bg={isSelected ? 'var(--mantine-color-gray-1)' : undefined}
            style={{cursor: 'pointer', display: 'flex', alignItems: 'center', gap: 12}}
        >
            {isMultiSelectMode && (
                <Checkbox
                    checked={isSelected}
                    aria-label={`Select ${name}`}
                    onChange={onToggleSelection}
                    onClick={(e) => e.stopPropagation()}
                />
            )}
            <Avatar color="brand" radius="xl">{initials}</Avatar>
            <Box style={{flex: 1, minWidth: 0}}>
                <Text fz="sm" truncate>
                    <HighlightedText text={name} term={highlightTerm}/>
                </Text>
                <Text fz="xs" c="dimmed">
                    {type === OtherMessagePartyType.Courier ? 'Courier' : 'Staff'}
                </Text>
            </Box>
            {status && (
                <Box
                    w={10}
                    h={10}
                    style={{
                        borderRadius: '50%',
                        background: `var(--mantine-color-${getStatusColor(status)}-filled)`,
                        flexShrink: 0,
                    }}
                />
            )}
        </Box>
    );
}
