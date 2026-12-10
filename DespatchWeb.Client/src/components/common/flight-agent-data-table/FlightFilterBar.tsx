import React from 'react';
import {Button, Group, Menu, Text, Tooltip} from '@mantine/core';
import {Check, Navigation, X} from 'lucide-react';
import {IconPlaneArrival, IconPlaneDeparture} from '@tabler/icons-react';
import {Icon} from '../icon/Icon';

import {type AirportSuggestion, type FlightAgentDataTableProps} from './types';

import {AirlineChip} from './TablePrimitives';

// Airport picker - one component for what were two near-identical MUI menus.
// Mantine anchors to its own Menu.Target, so the `anchorEl` state both menus carried
// is gone rather than ported; the trigger now lives inside the menu it opens.
const AirportMenu: React.FC<{
    label: string;
    placeholder: string;
    icon: React.ReactNode;
    selected?: AirportSuggestion;
    options?: AirportSuggestion[];
    onChange: (airport: AirportSuggestion | null) => void;
    formatAirportCodeForDropdown: FlightAgentDataTableProps['formatAirportCodeForDropdown'];
}> = ({label, placeholder, icon, selected, options, onChange, formatAirportCodeForDropdown}) => (
    <Menu position="bottom-start" withinPortal>
        <Menu.Target>
            <Button
                aria-label={label}
                variant="default"
                h={24}
                px={8}
                leftSection={icon}
                styles={{
                    label: {fontSize: 11, fontWeight: 500},
                    section: {marginInlineEnd: 2},
                }}
            >
                {selected ? formatAirportCodeForDropdown(selected.text) : placeholder}
            </Button>
        </Menu.Target>
        <Menu.Dropdown>
            {selected ? (
                <Menu.Item
                    leftSection={<Icon lucide={X} size={18}/>}
                    onClick={() => onChange(null)}
                >
                    Clear selection
                </Menu.Item>
            ) : null}
            {options?.map((airport) => (
                <Menu.Item
                    key={airport.id}
                    data-selected={selected?.id === airport.id}
                    // leftSection reserves the glyph column on every item, which is what
                    // the old fixed-width spacer Box was doing by hand.
                    leftSection={selected?.id === airport.id
                        ? <Icon lucide={Check} size={18}/>
                        : undefined}
                    onClick={() => onChange(airport)}
                >
                    {airport.text}
                </Menu.Item>
            ))}
        </Menu.Dropdown>
    </Menu>
);

// Flight filter bar - extracted to deduplicate (was copy-pasted in two branches)
export const FlightFilterBar: React.FC<{
    activeAirlineOptions: FlightAgentDataTableProps['activeAirlineOptions'];
    selectedAirline: FlightAgentDataTableProps['selectedAirline'];
    selectedOutboundAirport: FlightAgentDataTableProps['selectedOutboundAirport'];
    selectedInboundAirport: FlightAgentDataTableProps['selectedInboundAirport'];
    outboundAirportOptions: FlightAgentDataTableProps['outboundAirportOptions'];
    inboundAirportOptions: FlightAgentDataTableProps['inboundAirportOptions'];
    includeNearbyAirports: FlightAgentDataTableProps['includeNearbyAirports'];
    onFilterFlightsByAirline: FlightAgentDataTableProps['onFilterFlightsByAirline'];
    onToggleNearbyAirports: FlightAgentDataTableProps['onToggleNearbyAirports'];
    onOutboundAirportChange: FlightAgentDataTableProps['onOutboundAirportChange'];
    onInboundAirportChange: FlightAgentDataTableProps['onInboundAirportChange'];
    formatAirportCodeForDropdown: FlightAgentDataTableProps['formatAirportCodeForDropdown'];
}> = ({
    activeAirlineOptions,
    selectedAirline,
    selectedOutboundAirport,
    selectedInboundAirport,
    outboundAirportOptions,
    inboundAirportOptions,
    includeNearbyAirports,
    onFilterFlightsByAirline,
    onToggleNearbyAirports,
    onOutboundAirportChange,
    onInboundAirportChange,
    formatAirportCodeForDropdown,
}) => {

    return (
        <>
            <Group
                gap={4}
                p={4}
                align="center"
                style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
            >
                <AirlineChip
                    code="ALL"
                    label="All"
                    tooltip="Show all airlines"
                    isSelected={!selectedAirline}
                    onClick={() => onFilterFlightsByAirline(null)}
                />
                {activeAirlineOptions?.map((airline) => (
                    <AirlineChip
                        key={airline.id}
                        code={airline.text}
                        tooltip={airline.fullAirlineName || airline.text}
                        isSelected={selectedAirline?.id === airline.id}
                        onClick={() => onFilterFlightsByAirline(airline)}
                    />
                ))}

                <div style={{flex: 1}}/>

                {/* Departure airport selector */}
                <AirportMenu
                    label="Departure airport"
                    placeholder="From"
                    icon={<Icon tabler={IconPlaneDeparture} size={14}/>}
                    selected={selectedOutboundAirport}
                    options={outboundAirportOptions}
                    onChange={onOutboundAirportChange}
                    formatAirportCodeForDropdown={formatAirportCodeForDropdown}
                />

                <Text c="dimmed" fz={11}>→</Text>

                {/* Arrival airport selector */}
                <AirportMenu
                    label="Arrival airport"
                    placeholder="To"
                    icon={<Icon tabler={IconPlaneArrival} size={14}/>}
                    selected={selectedInboundAirport}
                    options={inboundAirportOptions}
                    onChange={onInboundAirportChange}
                    formatAirportCodeForDropdown={formatAirportCodeForDropdown}
                />

                {/* Nearby-airport toggle: lets Cirium include flights from alternate airports near
                    the selected ones (useful for charters operating out of secondary fields). */}
                <Tooltip label="Include flights from nearby alternate airports" withArrow position="top">
                    <Button
                        onClick={() => onToggleNearbyAirports(!includeNearbyAirports)}
                        aria-pressed={includeNearbyAirports}
                        variant={includeNearbyAirports ? 'filled' : 'default'}
                        h={24}
                        px={8}
                        ml={4}
                        leftSection={<Icon lucide={Navigation} size={14}/>}
                        styles={{
                            label: {fontSize: 11, fontWeight: 500},
                            section: {marginInlineEnd: 2},
                        }}
                    >
                        Nearby
                    </Button>
                </Tooltip>
            </Group>

        </>
    );
};
