import React from 'react';
import {Group, Stack, Text, ThemeIcon, alpha} from '@mantine/core';

import {IconPlane, IconPlaneArrival, IconPlaneDeparture, IconPlaneTilt} from '@tabler/icons-react';
import {Icon} from '../icon/Icon';

import {type FlightSegment} from './types';

import {formatDateTime} from './tableUtils';

const SegmentEndpoint: React.FC<{
    icon: React.ReactNode;
    color: string;
    code: string;
    time: React.ReactNode;
    terminal?: string;
}> = ({icon, color, code, time, terminal}) => (
    <Stack align="center" gap={0} miw={72}>
        <ThemeIcon
            size={32}
            radius="xl"
            variant="default"
            mb={4}
            style={{border: '1px solid var(--mantine-color-default-border)', color}}
        >
            {icon}
        </ThemeIcon>
        <Text fz={13} fw={700} style={{letterSpacing: '0.5px'}}>{code}</Text>
        <Text fz={11} fw={500} c="dimmed">{time}</Text>
        {terminal ? <Text fz={10} c="dimmed" mt={2}>Terminal {terminal}</Text> : null}
    </Stack>
);

// Segment details row - extracted to module level (rerender-no-inline-components)
export const SegmentDetailsRow: React.FC<{
    segments: FlightSegment[];
    getConnectionTime: (firstSegment: FlightSegment, secondSegment: FlightSegment) => string;
    formatMinutesToTime: (minutes: number) => string;
}> = ({segments, getConnectionTime, formatMinutesToTime}) => {
    const primary = 'var(--mantine-primary-color-filled)';
    const success = 'var(--mantine-color-green-6)';
    const dash = `repeating-linear-gradient(90deg, ${primary}, ${primary} 4px, transparent 4px, transparent 8px)`;

    return (
        <div
            style={{
                padding: 16,
                backgroundColor: alpha(primary, 0.02),
                borderTop: `1px solid ${alpha(primary, 0.08)}`,
                borderBottom: `1px solid ${alpha(primary, 0.08)}`,
            }}
        >
            {/* Timeline container */}
            <Group align="stretch" gap={0} wrap="nowrap" style={{position: 'relative'}}>
                {segments.map((segment: FlightSegment, index: number) => (
                    <React.Fragment key={segment.segmentOrder}>
                        {/* Segment Card */}
                        <Group align="center" gap={12} wrap="nowrap" style={{flex: 1, minWidth: 0}}>
                            <SegmentEndpoint
                                icon={<Icon tabler={IconPlaneDeparture} size={16}/>}
                                color={primary}
                                code={segment.departureAirportFsCode}
                                time={formatDateTime(segment.departureTime)}
                                terminal={segment.departureTerminal}
                            />

                            {/* Flight path line with details */}
                            <Stack align="center" gap={0} mx={8} style={{flex: 1, minWidth: 80}}>
                                {/* Flight info chip */}
                                <Group
                                    gap={4}
                                    wrap="nowrap"
                                    px={8}
                                    py={2}
                                    mb={4}
                                    bg="var(--mantine-color-body)"
                                    style={{
                                        border: '1px solid var(--mantine-color-default-border)',
                                        borderRadius: 'var(--mantine-radius-sm)',
                                    }}
                                >
                                    <Icon tabler={IconPlane} size={12} style={{color: primary, transform: 'rotate(90deg)'}}/>
                                    <Text fz={10} fw={600} c={primary}>
                                        {segment.carrierFsCode}{segment.flightNumber}
                                    </Text>
                                </Group>

                                {/* Dashed line */}
                                <Group gap={0} wrap="nowrap" align="center" w="100%" h={2}>
                                    <div style={{flex: 1, height: 2, background: dash, opacity: 0.5}}/>
                                    <Icon tabler={IconPlane} size={14} style={{color: primary, transform: 'rotate(90deg)', margin: '0 4px'}}/>
                                    <div style={{flex: 1, height: 2, background: dash, opacity: 0.5}}/>
                                </Group>

                                {/* Duration */}
                                <Text fz={10} fw={500} c="dimmed" mt={4}>
                                    {formatMinutesToTime(segment.elapsedTime)}
                                </Text>
                            </Stack>

                            <SegmentEndpoint
                                icon={<Icon tabler={IconPlaneArrival} size={16}/>}
                                color={success}
                                code={segment.arrivalAirportFsCode}
                                time={formatDateTime(segment.arrivalTime)}
                                terminal={segment.arrivalTerminal}
                            />
                        </Group>

                        {/* Connection/Layover indicator */}
                        {index < segments.length - 1 ? (
                            <Stack align="center" justify="center" mx={16} miw={80}>
                                <Group
                                    gap={4}
                                    wrap="nowrap"
                                    px={12}
                                    py={4}
                                    style={{
                                        backgroundColor: 'var(--mantine-color-orange-light)',
                                        border: '1px solid var(--mantine-color-orange-3)',
                                        borderRadius: 'var(--mantine-radius-sm)',
                                    }}
                                >
                                    <Icon tabler={IconPlaneTilt} size={16} style={{color: 'var(--mantine-color-orange-light-color)'}}/>
                                    <div style={{textAlign: 'center'}}>
                                        <Text fz={11} fw={600} c="var(--mantine-color-orange-light-color)" lh={1.2}>
                                            {getConnectionTime(segment, segments[index + 1] ?? segment)}
                                        </Text>
                                        <Text fz={9} c="var(--mantine-color-orange-light-color)" tt="uppercase" style={{letterSpacing: '0.5px'}}>
                                            Layover
                                        </Text>
                                    </div>
                                </Group>
                            </Stack>
                        ) : null}
                    </React.Fragment>
                ))}
            </Group>
        </div>
    );
};
