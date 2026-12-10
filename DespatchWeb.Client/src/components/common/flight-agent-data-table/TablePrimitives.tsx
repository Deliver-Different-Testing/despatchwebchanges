import React from 'react';
import {ActionIcon, Badge, Button, Progress, Table, Tooltip} from '@mantine/core';

import {IconPlane} from '@tabler/icons-react';
import {Icon} from '../icon/Icon';


// Loading indicator - extracted to module level (rerender-no-inline-components)
// Mantine has no indeterminate progress bar; an animated full-width Section is the
// busy affordance and keeps role="progressbar".
export const CompactTable: React.FC<{children: React.ReactNode}> = ({children}) => (
    <Table.ScrollContainer minWidth={0} type="native" style={{flex: 1, minHeight: 0}}>
        <Table
            stickyHeader
            highlightOnHover
            fz={11}
            verticalSpacing={4}
            horizontalSpacing={8}
        >
            {children}
        </Table>
    </Table.ScrollContainer>
);

export const LoadingIndicator: React.FC = () => (
    <Progress.Root size={4} radius={0}>
        <Progress.Section value={100} animated aria-label="Loading"/>
    </Progress.Root>
);

// Row action button - extracted to module level (rerender-no-inline-components).
// Named to leave `ActionIcon` free for Mantine's component of that name.
export const RowActionButton: React.FC<{
    icon: React.ReactNode;
    tooltip: string;
    onClick: () => void;
    disabled?: boolean;
}> = ({icon, tooltip, onClick, disabled}) => (
    <Tooltip label={tooltip} position="left">
        <ActionIcon
            variant="subtle"
            color="gray"
            size="sm"
            onClick={onClick}
            disabled={disabled}
            aria-label={tooltip}
        >
            {icon}
        </ActionIcon>
    </Tooltip>
);

// Charter indicator chip - extracted to module level (rerender-no-inline-components)
export const CharterChip: React.FC<{ description?: string }> = ({description}) => (
    <Tooltip label={description || 'Charter flight'} withArrow position="top">
        {/* `tt="none"` is required: Mantine's Badge uppercases its label by default. */}
        <Badge color="orange" variant="light" h={16} px={4} fz={9} fw={600} tt="none">
            Charter
        </Badge>
    </Tooltip>
);

// Airline chip component - extracted to module level (rerender-no-inline-components)
export const AirlineChip: React.FC<{
    code: string;
    label?: string;
    tooltip?: string;
    isSelected?: boolean;
    onClick: () => void;
}> = ({code, label, tooltip, isSelected, onClick}) => {
    const button = (
        <Button
            onClick={onClick}
            h={24}
            px={8}
            miw={0}
            variant={isSelected ? 'filled' : 'default'}
            leftSection={<Icon tabler={IconPlane} size={14}/>}
            styles={{
                label: {fontSize: 11, fontWeight: 500, whiteSpace: 'nowrap'},
                section: {marginInlineEnd: 2},
            }}
        >
            {label || code}
        </Button>
    );

    if (tooltip) {
        return (
            <Tooltip label={tooltip} withArrow position="top">
                {button}
            </Tooltip>
        );
    }

    return button;
};
