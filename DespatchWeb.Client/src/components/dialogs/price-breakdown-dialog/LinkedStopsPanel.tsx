import React, {useCallback, useEffect, useRef, useState} from 'react';
import {Alert, Badge, Box, Button, Group, List, Paper, Skeleton, Stack, Text} from '@mantine/core';
import {errorMessageOf} from '../../../utils/errorMessage';
import {formatCurrencyOrDash} from '../../../utils/currencyUtils';
import type {LinkedStop, StopMilesTarget} from '../../../types/linkedStop';

export interface LinkedStopsPanelProps {
    jobId: number;
    onGetLinkedStops: () => Promise<LinkedStop[]>;
    /** Opens the miles editor for a stop and resolves true when a change was saved; omit to hide the edit buttons. */
    onEditStopMiles?: (stop: LinkedStop, target: StopMilesTarget) => Promise<boolean>;
    /** Unit shown after each distance; follows the tenant. */
    distanceUnit?: 'mi' | 'km';
}

type LoadState =
    | {status: 'loading'}
    | {status: 'error'; message: string}
    | {status: 'ready'; stops: LinkedStop[]};

export const LinkedStopsPanel: React.FC<LinkedStopsPanelProps> = ({jobId, onGetLinkedStops, onEditStopMiles, distanceUnit = 'mi'}) => {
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

    const editMiles = useCallback(async (stop: LinkedStop, target: StopMilesTarget) => {
        if (onEditStopMiles && await onEditStopMiles(stop, target)) load();
    }, [onEditStopMiles, load]);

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
                                        {stop.driverPayDistance != null && (
                                            <Text size="xs" c="dimmed" aria-label={`Driver pay miles: ${stop.driverPayDistance}`}>
                                                Driver pay: {stop.driverPayDistance} {distanceUnit}
                                            </Text>
                                        )}
                                    </Box>
                                    <Group gap="lg" wrap="nowrap" align="flex-start" style={{whiteSpace: 'nowrap'}}>
                                        <Box ta="right">
                                            <Text size="xs" c="dimmed">{stop.milesAreManual ? 'Miles' : 'Default miles added'}</Text>
                                            <Group gap={6} justify="flex-end" wrap="nowrap">
                                                {stop.milesAreManual && <Badge size="xs" color="orange" variant="light">Manual</Badge>}
                                                <Text size="sm"
                                                      aria-label={stop.milesAdded == null
                                                          ? 'Default miles added not available'
                                                          : `${stop.milesAreManual ? 'Miles' : 'Default miles added'}: ${stop.milesAdded}`}>
                                                    {stop.milesAdded == null ? '—' : `${stop.milesAdded} ${distanceUnit}`}
                                                </Text>
                                            </Group>
                                        </Box>
                                        {stop.totalAmount != null && (
                                            <>
                                                <Amount label="Base" value={stop.baseAmount}/>
                                                <Amount label="Stop miles" value={stop.milesAmount}/>
                                                <Amount label="Fuel" value={stop.fuelAmount}/>
                                                <Amount label="Total" value={stop.totalAmount} bold/>
                                            </>
                                        )}
                                        {onEditStopMiles && (
                                            <Stack gap={4}>
                                                <Button size="compact-xs" variant="light"
                                                        aria-label={`Edit miles for ${stop.jobNumber}`}
                                                        onClick={() => void editMiles(stop, 'billed')}>
                                                    Edit miles
                                                </Button>
                                                <Button size="compact-xs" variant="subtle"
                                                        aria-label={`Edit driver pay miles for ${stop.jobNumber}`}
                                                        onClick={() => void editMiles(stop, 'driverPay')}>
                                                    Driver pay miles
                                                </Button>
                                            </Stack>
                                        )}
                                    </Group>
                                </Group>
                            </List.Item>
                        ))}
                    </List>
                </Paper>
            )}
        </Box>
    );
};

const Amount: React.FC<{label: string; value: number | null | undefined; bold?: boolean}> = ({label, value, bold}) => (
    <Box ta="right">
        <Text size="xs" c="dimmed">{label}</Text>
        <Text size="sm" fw={bold ? 600 : undefined}>{formatCurrencyOrDash(value)}</Text>
    </Box>
);
