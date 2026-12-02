import React, {useCallback, useEffect, useRef, useState} from 'react';
import {Alert, Badge, Box, Button, Group, List, Paper, Skeleton, Stack, Text} from '@mantine/core';
import {errorMessageOf} from '../../../utils/errorMessage';
import type {LinkedStop} from '../../../types/linkedStop';

export interface LinkedStopsPanelProps {
    jobId: number;
    onGetLinkedStops: () => Promise<LinkedStop[]>;
}

type LoadState =
    | {status: 'loading'}
    | {status: 'error'; message: string}
    | {status: 'ready'; stops: LinkedStop[]};

export const LinkedStopsPanel: React.FC<LinkedStopsPanelProps> = ({jobId, onGetLinkedStops}) => {
    const [state, setState] = useState<LoadState>({status: 'loading'});
    const fetchRef = useRef(onGetLinkedStops);
    fetchRef.current = onGetLinkedStops;

    const load = useCallback(() => {
        let cancelled = false;
        setState({status: 'loading'});
        fetchRef.current()
            .then((stops) => {
                if (!cancelled) setState({status: 'ready', stops});
            })
            .catch((error: unknown) => {
                if (!cancelled) setState({status: 'error', message: errorMessageOf(error, 'Could not load linked stops')});
            });
        return () => {
            cancelled = true;
        };
    }, []);

    useEffect(() => load(), [load, jobId]);

    const count = state.status === 'ready' ? state.stops.length : 0;
    const countLabel = `${count} ${count === 1 ? 'linked stop' : 'linked stops'}`;

    return (
        <Box mt="lg" component="section" aria-labelledby="linked-stops-heading">
            <Group gap="sm" mb="sm" wrap="nowrap">
                <Text id="linked-stops-heading" fw={600} fz="lg">Linked stops</Text>
                {state.status === 'ready' && count > 0 && (
                    <Badge size="sm" color="gray" variant="light">{countLabel}</Badge>
                )}
            </Group>

            {state.status === 'loading' && (
                <Stack gap="xs" role="status" aria-label="Loading linked stops">
                    <Skeleton height={18} width="60%"/>
                    <Skeleton height={18} width="45%"/>
                </Stack>
            )}

            {state.status === 'error' && (
                <Alert color="red" variant="light" role="alert">
                    <Group justify="space-between" wrap="nowrap">
                        <Text size="sm">{state.message}</Text>
                        <Button size="compact-sm" variant="subtle" onClick={load}>Try again</Button>
                    </Group>
                </Alert>
            )}

            {state.status === 'ready' && count === 0 && (
                <Text size="sm" c="dimmed" role="status">No additional stops on this delivery.</Text>
            )}

            {state.status === 'ready' && count > 0 && (
                <Paper withBorder radius="lg" p="md">
                    <List type="ordered" spacing="sm" aria-label={countLabel}>
                        {state.stops.map((stop) => (
                            <List.Item key={stop.jobId}>
                                <Group justify="space-between" wrap="nowrap" align="flex-start">
                                    <Box>
                                        <Text fw={500} size="sm">{stop.jobNumber}</Text>
                                        <Text size="sm" c="dimmed">{stop.address || 'Address not recorded'}</Text>
                                    </Box>
                                    <Box ta="right" style={{whiteSpace: 'nowrap'}}>
                                        <Text size="xs" c="dimmed">Default miles added</Text>
                                        <Text size="sm"
                                              aria-label={stop.milesAdded == null ? 'Default miles added not available' : `Default miles added: ${stop.milesAdded}`}>
                                            {stop.milesAdded == null ? '—' : `${stop.milesAdded} mi`}
                                        </Text>
                                    </Box>
                                </Group>
                            </List.Item>
                        ))}
                    </List>
                </Paper>
            )}
        </Box>
    );
};
