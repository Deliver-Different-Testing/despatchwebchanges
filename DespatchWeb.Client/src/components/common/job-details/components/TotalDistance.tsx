/**
 * TotalDistance - Centered distance indicator between address and fields sections.
 */

import React from 'react';
import {ActionIcon, Badge, Collapse, Group, Text} from '@mantine/core';
import {IconPencil, IconRoute} from '@tabler/icons-react';
import {Icon} from '../../icon/Icon';

interface TotalDistanceProps {
    distance: number;
    isUsCustomer: boolean;
    visible: boolean;
    /** The distance was typed in by staff rather than measured. */
    isManual?: boolean;
    /** When given, an edit control is shown that calls this. */
    onEdit?: () => void;
}

export const TotalDistance = React.memo(function TotalDistance({
    distance, isUsCustomer, visible, isManual = false, onEdit,
}: TotalDistanceProps) {
    const unit = isUsCustomer ? 'miles' : 'km';

    // Mantine v9 spells MUI's `in` as `expanded` (an unknown `in` falls through
    // to the DOM and the collapse silently never opens), and `keepMounted={false}`
    // is its `unmountOnExit`: without it the collapsed row stays in the DOM but
    // leaves the a11y tree.
    return (
        <Collapse expanded={visible && (!!distance || isManual)} keepMounted={false}>
            <Group
                justify="center"
                gap={8}
                style={{
                    backgroundColor: 'var(--mantine-color-gray-1)',
                    borderRadius: 'var(--mantine-radius-lg)',
                    border: '1px solid var(--mantine-color-default-border)',
                    paddingBlock: 8,
                    paddingInline: 16,
                }}
            >
                <Icon
                    tabler={IconRoute}
                    size={18}
                    color="var(--mantine-primary-color-filled)"
                    style={{opacity: 0.7}}
                    aria-hidden
                />
                <Text style={{fontSize: '0.875rem', fontWeight: 600}}>
                    {distance ? distance.toFixed(1) : 0} {unit}
                </Text>
                {isManual && <Badge variant="light" size="sm">Manual</Badge>}
                {onEdit && (
                    <ActionIcon variant="subtle" size="sm" aria-label="Edit miles" onClick={onEdit}>
                        <Icon tabler={IconPencil} size={16} aria-hidden/>
                    </ActionIcon>
                )}
            </Group>
        </Collapse>
    );
});
