import React from 'react';
import {Badge, Group, Text, Tooltip} from '@mantine/core';
import {CircleCheck, CircleMinus, CircleX, Clock, TriangleAlert, type LucideIcon} from 'lucide-react';

import {Icon} from '../icon/Icon';
import type {AgentComplianceBadge, AgentComplianceBadgeTone} from '../../../types/agent';

const TONE_COLOR: Record<AgentComplianceBadgeTone, string> = {
    green: 'green',
    amber: 'yellow',
    red: 'red',
    grey: 'gray',
};

const KEY_ICON: Record<string, LucideIcon> = {
    approved: CircleCheck,
    expires_soon: TriangleAlert,
    pending: Clock,
    expired: CircleX,
    not_approved: CircleX,
    out_of_date: CircleMinus,
};

const AS_AT = /as at (\d{1,2} \w{3} \d{4})/;

interface ComplianceBadgeProps {
    badge: AgentComplianceBadge;
}

/** An agent's status on one document type: icon, words and colour together, with the "as at" date beside it. */
export const ComplianceBadge: React.FC<ComplianceBadgeProps> = ({badge}) => {
    const asAt = AS_AT.exec(badge.detail)?.[1];
    const GlyphIcon = KEY_ICON[badge.key] ?? CircleMinus;

    return (
        <Tooltip label={badge.detail} multiline maw={260} withArrow>
            <Group gap={4} wrap="nowrap">
                <Badge
                    variant="light"
                    size="sm"
                    tt="none"
                    fw={500}
                    color={TONE_COLOR[badge.tone] ?? 'gray'}
                    leftSection={<Icon lucide={GlyphIcon} size={12}/>}
                >
                    {badge.label}
                </Badge>
                {asAt && (
                    <Text fz={10} c="dimmed" component="span">
                        as at {asAt}
                    </Text>
                )}
            </Group>
        </Tooltip>
    );
};
