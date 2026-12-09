import React from 'react';
import {ActionIcon, Badge, Box, Button, Collapse, Group, Stack, Table, Text, TextInput} from '@mantine/core';
import {ChevronDown, ChevronUp, Info, Plus, Search} from 'lucide-react';
import {IconPlane, IconPlaneDeparture} from '@tabler/icons-react';
import {Icon} from '../icon/Icon';
import {SortableTh} from '../data-table';

import {NoData} from '../no-data/NoData';
import {type FlightAgentDataTableProps} from './types';
import {openFlightDetailsDialog} from '../../dialogs/flight-details-dialog';

import {formatCurrency} from '../../../utils/currencyUtils';
import {type FlightSortState} from './useFlightSort';
import {AIRLINE_CHIP_COLORS, formatDateTime} from './tableUtils';
import {CharterChip, CompactTable, LoadingIndicator, RowActionButton} from './TablePrimitives';
import {FlightFilterBar} from './FlightFilterBar';
import {SegmentDetailsRow} from './SegmentDetailsRow';

export const FlightSection: React.FC<FlightAgentDataTableProps & FlightSortState> = ({
    flightsLoading,
    flightSearchText,
    flightMessage,
    activeAirlineOptions,
    selectedAirline,
    includeNearbyAirports,
    outboundAirportOptions,
    inboundAirportOptions,
    selectedOutboundAirport,
    selectedInboundAirport,
    showNoJobSelectedMessage,
    showJobHasAssignedFlightMessage,
    showMissingAirportInfoMessage,
    showNoFlightsAvailableMessage,
    showFlightList,
    onFlightSearchChange,
    onFilterFlightsByAirline,
    onToggleNearbyAirports,
    onOutboundAirportChange,
    onInboundAirportChange,
    onAddFlightToJob,
    isAssigningFlight,
    onLoadMoreFlights,
    onLoadNextDayFlights,
    formatAirportCodeForDropdown,
    getConnectionTime,
    formatMinutesToTime,
    isUsCustomer,
    expandedFlights,
    flightSortKey,
    flightSortDirection,
    sortedFlights,
    toggleFlightExpand,
    handleFlightSort,
}) => {
const flightFilterBar = (
    <FlightFilterBar
        activeAirlineOptions={activeAirlineOptions}
        selectedAirline={selectedAirline}
        selectedOutboundAirport={selectedOutboundAirport}
        selectedInboundAirport={selectedInboundAirport}
        outboundAirportOptions={outboundAirportOptions}
        inboundAirportOptions={inboundAirportOptions}
        includeNearbyAirports={includeNearbyAirports}
        onFilterFlightsByAirline={onFilterFlightsByAirline}
        onToggleNearbyAirports={onToggleNearbyAirports}
        onOutboundAirportChange={onOutboundAirportChange}
        onInboundAirportChange={onInboundAirportChange}
        formatAirportCodeForDropdown={formatAirportCodeForDropdown}
    />
);

    if (flightsLoading) {
        return <LoadingIndicator/>;
    }

    if (showNoJobSelectedMessage) {
        return (
            <NoData
                title="No job selected"
                message="Select a job to see flight options"
                icon={<Icon tabler={IconPlaneDeparture}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showJobHasAssignedFlightMessage) {
        return (
            <NoData
                title="Flight already assigned"
                message="A flight has already been assigned to this job. This can be found in the job details widget."
                icon={<Icon tabler={IconPlaneDeparture}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showMissingAirportInfoMessage) {
        return (
            <NoData
                title="Missing airport info"
                message="Airport information not applicable or not provided for this job."
                icon={<Icon tabler={IconPlane}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showNoFlightsAvailableMessage) {
        return (
            <Stack gap={0} h="100%">
                {flightFilterBar}

                <NoData
                    title="No flights found"
                    message={flightMessage || "No flights match the specified criteria."}
                    icon={<Icon tabler={IconPlaneDeparture}/>}
                    showAction={false}
                    isUsCustomer={isUsCustomer}
                />
            </Stack>
        );
    }

    if (showFlightList) {
        return (
            <Stack gap={0} h="100%">
                {flightFilterBar}

                {/* Search input - compact */}
                <Box px={4} py={4} style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}>
                    <TextInput
                        size="xs"
                        placeholder="Search flights…"
                        value={flightSearchText}
                        onChange={(e) => onFlightSearchChange(e.currentTarget.value)}
                        leftSection={<Icon lucide={Search} size={16}/>}
                    />
                </Box>

                {/* Flight table - compact */}
                <CompactTable>
                    <Table.Thead>
                        <Table.Tr>
                            <SortableTh
                                active={flightSortKey === 'airline'}
                                direction={flightSortKey === 'airline' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('airline')}
                            >
                                Airline
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'flightNumber'}
                                direction={flightSortKey === 'flightNumber' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('flightNumber')}
                            >
                                Flight
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'departureTime'}
                                direction={flightSortKey === 'departureTime' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('departureTime')}
                            >
                                Depart
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'arrivalTime'}
                                direction={flightSortKey === 'arrivalTime' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('arrivalTime')}
                            >
                                Arrive
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'elapsedTime'}
                                direction={flightSortKey === 'elapsedTime' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('elapsedTime')}
                            >
                                Dur
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'stops'}
                                direction={flightSortKey === 'stops' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('stops')}
                            >
                                Stops
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'amount'}
                                direction={flightSortKey === 'amount' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('amount')}
                            >
                                Rate
                            </SortableTh>
                            <SortableTh
                                active={flightSortKey === 'aircraft'}
                                direction={flightSortKey === 'aircraft' ? flightSortDirection : 'asc'}
                                onSort={() => handleFlightSort('aircraft')}
                            >
                                Aircraft
                            </SortableTh>
                            <SortableTh sortable={false} align="right">Act</SortableTh>
                        </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                        {sortedFlights.map((flight, index) => {
                            const flightId = flight.connectionId || flight.flightNumber;
                            const isExpanded = expandedFlights.has(flightId);

                            return (
                                <React.Fragment key={`${flightId}-${index}`}>
                                    <Table.Tr>
                                        <Table.Td>
                                            <Group gap={2} wrap="nowrap">
                                                <Text
                                                    fz={10}
                                                    fw={600}
                                                    px={4}
                                                    py={1}
                                                    style={{
                                                        borderRadius: 'var(--mantine-radius-xs)',
                                                        backgroundColor: AIRLINE_CHIP_COLORS.bg,
                                                        color: AIRLINE_CHIP_COLORS.text,
                                                        border: `1px solid ${AIRLINE_CHIP_COLORS.border}`,
                                                    }}
                                                >
                                                    {flight.airline}
                                                </Text>
                                                {flight.isCodeShare && (
                                                    <Text fz={10} c="light-dark(var(--mantine-color-yellow-6), var(--mantine-color-yellow-4))">*</Text>
                                                )}
                                            </Group>
                                        </Table.Td>
                                        <Table.Td>
                                            <Group gap={2} wrap="nowrap">
                                                <Text fz={11} fw={500}>
                                                    {flight.flightNumber}
                                                </Text>
                                                {flight.isCharter && (
                                                    <CharterChip description={flight.serviceTypeDescription}/>
                                                )}
                                                {flight.isMultiSegment && (
                                                    <ActionIcon
                                                        variant="subtle"
                                                        color="gray"
                                                        size="xs"
                                                        onClick={() => toggleFlightExpand(flightId)}
                                                        aria-label={isExpanded ? 'Collapse segments' : 'Expand segments'}
                                                        aria-expanded={isExpanded}
                                                    >
                                                        <Icon lucide={isExpanded ? ChevronUp : ChevronDown} size={14}/>
                                                    </ActionIcon>
                                                )}
                                            </Group>
                                        </Table.Td>
                                        <Table.Td>
                                            <Text fz={11}>
                                                {formatDateTime(flight.departureTime)}
                                            </Text>
                                            <Text fz={10} fw={600}>
                                                {flight.departureAirport}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td>
                                            <Text fz={11}>
                                                {formatDateTime(flight.arrivalTime)}
                                            </Text>
                                            <Text fz={10} fw={600}>
                                                {flight.arrivalAirport}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td>
                                            <Text fz={11}>
                                                {flight.elapsedTime ? formatMinutesToTime(flight.elapsedTime) : flight.duration}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td>
                                            {flight.stops === 0 ? (
                                                <Text fz={10} fw={600} c="light-dark(var(--mantine-color-green-6), var(--mantine-color-green-4))">
                                                    Nonstop
                                                </Text>
                                            ) : (
                                                <Badge
                                                    variant="light"
                                                    color="orange"
                                                    size="xs"
                                                    tt="none"
                                                    fz={10}
                                                >
                                                    {flight.stops} stop{flight.stops > 1 ? 's' : ''}
                                                </Badge>
                                            )}
                                        </Table.Td>
                                        <Table.Td>
                                            <Text fz={11} fw={600}>
                                                {formatCurrency(flight.amount)}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td>
                                            <Text fz={10}>
                                                {flight.aircraft || '-'}
                                            </Text>
                                        </Table.Td>
                                        <Table.Td align="right">
                                            <Group gap={0} justify="flex-end" wrap="nowrap">
                                                <RowActionButton
                                                    icon={<Icon lucide={Plus} size={16}/>}
                                                    tooltip="Assign flight"
                                                    onClick={() => onAddFlightToJob(flight)}
                                                    disabled={isAssigningFlight}
                                                />
                                                <RowActionButton
                                                    icon={<Icon lucide={Info} size={16}/>}
                                                    tooltip="More info"
                                                    onClick={() => openFlightDetailsDialog(flight as unknown as Parameters<typeof openFlightDetailsDialog>[0])}
                                                />
                                            </Group>
                                        </Table.Td>
                                    </Table.Tr>
                                    {flight.isMultiSegment && (
                                        <Table.Tr>
                                            <Table.Td colSpan={9} p={0} style={{border: 'none'}}>
                                                <Collapse expanded={isExpanded}>
                                                    <SegmentDetailsRow segments={flight.flightSegments} getConnectionTime={getConnectionTime} formatMinutesToTime={formatMinutesToTime}/>
                                                </Collapse>
                                            </Table.Td>
                                        </Table.Tr>
                                    )}
                                </React.Fragment>
                            );
                        })}
                    </Table.Tbody>
                </CompactTable>

                {/* Footer actions - compact */}
                <Group
                    gap={4}
                    p={4}
                    justify="flex-end"
                    style={{borderTop: '1px solid var(--mantine-color-default-border)'}}
                >
                    <Button variant="outline" size="compact-xs" onClick={onLoadMoreFlights} fz={11}>
                        More
                    </Button>
                    <Button variant="outline" size="compact-xs" onClick={onLoadNextDayFlights} fz={11}>
                        Next day
                    </Button>
                </Group>
            </Stack>
        );
    }

    return null;
};
