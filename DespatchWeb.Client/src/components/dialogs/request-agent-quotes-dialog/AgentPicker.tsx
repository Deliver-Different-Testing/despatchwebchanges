import React, {useEffect, useMemo, useRef, useState} from 'react';
import {Alert, Badge, Box, Button, CloseButton, Group, Loader, Stack, Text, TextInput} from '@mantine/core';
import {useDebouncedValue, useSessionStorage} from '@mantine/hooks';
import {AlertCircle, Check, Search} from 'lucide-react';

import {Icon} from '../../common/icon/Icon';
import {useAgentSearch} from '../../../hooks/useAgentQuoteRequests';
import type {AgentSearchParams, AgentSearchResult} from '../../../types/agentQuoteRequests';

export interface QuoteAgentChoice {
    agentId: number;
    agentName: string;
    phone?: string;
    email?: string;
    airports?: string[];
}

export const MAX_SUGGESTIONS = 10;
export const NO_EMAIL = 'no email, phone only';
const SEARCH_DEBOUNCE_MS = 300;
const AIRPORT_CODE = /^[A-Za-z]{3}$/;

/** A three-letter code is tried as an airport or metro code first (see the area fallback); anything else is a ZIP or town. */
export const toSearchParams = (query: string): AgentSearchParams => {
    const text = query.trim();
    if (!text) return {};
    return AIRPORT_CODE.test(text) ? {airport: text.toUpperCase()} : {area: text};
};

export const searchStorageKey = (jobId: number, leg: string) => `agentQuoteSearch:${jobId}:${leg}`;

const fromResult = (agent: AgentSearchResult): QuoteAgentChoice => ({
    agentId: agent.id,
    agentName: agent.name,
    phone: agent.phone,
    email: agent.bookingEmail,
    airports: agent.airports,
});

export interface AgentPickerProps {
    jobId: number;
    leg: string;
    /** Search text to start from when the dispatcher has not searched before: the job's airport or the leg ZIP. */
    defaultQuery: string;
    /** The job's own agents, shown while the search box is empty. */
    jobAgents: QuoteAgentChoice[];
    selected: QuoteAgentChoice[];
    onChange: (selected: QuoteAgentChoice[]) => void;
}

export const AgentPicker: React.FC<AgentPickerProps> = ({jobId, leg, defaultQuery, jobAgents, selected, onChange}) => {
    const [query, setQuery] = useSessionStorage<string>({
        key: searchStorageKey(jobId, leg),
        defaultValue: defaultQuery,
        getInitialValueInEffect: false,
    });
    const [debouncedQuery] = useDebouncedValue(query, SEARCH_DEBOUNCE_MS);
    const params = toSearchParams(debouncedQuery);
    const searching = !!params.airport || !!params.area;
    const airportSearch = useAgentSearch(params);
    const useAreaFallback = !!params.airport && airportSearch.isSuccess && airportSearch.data.length === 0;
    const areaSearch = useAgentSearch(useAreaFallback ? {area: debouncedQuery.trim()} : {}, {enabled: useAreaFallback});
    const search = useAreaFallback ? areaSearch : airportSearch;

    const optionRefs = useRef<(HTMLDivElement | null)[]>([]);
    const [active, setActive] = useState(0);

    const found = useMemo(() => (search.data ?? []).map(fromResult), [search.data]);
    const candidates = searching ? found : jobAgents;
    const shown = candidates.slice(0, MAX_SUGGESTIONS);
    const selectedIds = new Set(selected.map(agent => agent.agentId));

    useEffect(() => setActive(0), [debouncedQuery]);

    const toggle = (agent: QuoteAgentChoice) =>
        onChange(selectedIds.has(agent.agentId)
            ? selected.filter(item => item.agentId !== agent.agentId)
            : [...selected, agent]);

    const selectAll = () => onChange([...selected, ...shown.filter(agent => !selectedIds.has(agent.agentId))]);

    const focusOption = (index: number) => {
        const next = Math.max(0, Math.min(shown.length - 1, index));
        setActive(next);
        optionRefs.current[next]?.focus();
    };

    const onOptionKeyDown = (event: React.KeyboardEvent, index: number, agent: QuoteAgentChoice) => {
        switch (event.key) {
            case 'ArrowDown': event.preventDefault(); focusOption(index + 1); break;
            case 'ArrowUp': event.preventDefault(); focusOption(index - 1); break;
            case 'Home': event.preventDefault(); focusOption(0); break;
            case 'End': event.preventDefault(); focusOption(shown.length - 1); break;
            case ' ':
            case 'Enter': event.preventDefault(); toggle(agent); break;
        }
    };

    const metroAirports = useMemo(
        () => (params.airport && !useAreaFallback ? [...new Set(found.flatMap(agent => agent.airports ?? []))].sort() : []),
        [params.airport, useAreaFallback, found],
    );

    const status = (() => {
        if (searching && search.isLoading) return 'Searching agents';
        if (searching && search.isError) return '';
        if (shown.length === 0) return '';
        const extra = candidates.length > shown.length ? `, showing the first ${shown.length}` : '';
        return `${candidates.length} agent${candidates.length === 1 ? '' : 's'} found${extra}`;
    })();

    const renderList = () => {
        if (searching && search.isLoading) {
            return <Group p="sm"><Loader size="sm" aria-label="Searching agents"/><Text fz="sm">Searching agents</Text></Group>;
        }
        if (searching && search.isError) {
            return (
                <Alert color="red" icon={<Icon lucide={AlertCircle}/>} title="Couldn't search agents">
                    <Stack gap="xs" align="flex-start">
                        <Text fz="sm">{search.error?.message ?? 'Something went wrong.'}</Text>
                        <Button size="compact-sm" variant="default" onClick={() => void search.refetch()}>Try again</Button>
                    </Stack>
                </Alert>
            );
        }
        if (shown.length === 0) {
            return (
                <Text fz="sm" p="sm">
                    {searching
                        ? `No agents cover "${debouncedQuery.trim()}". Try an airport code, a metro code, a ZIP or a town.`
                        : 'No agents are loaded for this job. Search by airport code, metro code, ZIP or town.'}
                </Text>
            );
        }
        return (
            <Box role="listbox" aria-multiselectable="true" aria-label="Agents">
                {shown.map((agent, index) => {
                    const isSelected = selectedIds.has(agent.agentId);
                    return (
                        <Group
                            key={agent.agentId}
                            ref={node => {optionRefs.current[index] = node;}}
                            role="option"
                            aria-selected={isSelected}
                            tabIndex={index === active ? 0 : -1}
                            onClick={() => toggle(agent)}
                            onKeyDown={event => onOptionKeyDown(event, index, agent)}
                            onFocus={() => setActive(index)}
                            justify="space-between"
                            wrap="nowrap"
                            px="sm"
                            py={6}
                            style={{cursor: 'pointer'}}
                        >
                            <Box>
                                <Text fw={500} fz="sm">{agent.agentName}</Text>
                                <Text fz="xs" c="dimmed">
                                    {[agent.email ? null : NO_EMAIL, agent.phone, agent.airports?.join(', ')].filter(Boolean).join(' - ')}
                                </Text>
                            </Box>
                            {isSelected && <Icon lucide={Check} size={16}/>}
                        </Group>
                    );
                })}
            </Box>
        );
    };

    return (
        <Stack gap="xs">
            <TextInput
                label="Find agents"
                description="Airport or metro code (LAX, NYC), or a ZIP or town"
                leftSection={<Icon lucide={Search} size={16}/>}
                value={query}
                onChange={event => setQuery(event.currentTarget.value)}
            />
            {metroAirports.length > 1 && (
                <Group gap={4} role="group" aria-label={`Airports covered for ${params.airport}`}>
                    {metroAirports.map(code => <Badge key={code} variant="light">{code}</Badge>)}
                </Group>
            )}
            <Group justify="space-between">
                <Text fz="sm" role="status">{status}</Text>
                <Group gap="xs">
                    <Button size="compact-sm" variant="default" onClick={selectAll} disabled={shown.length === 0}>Select shown</Button>
                    <Button size="compact-sm" variant="default" onClick={() => onChange([])} disabled={selected.length === 0}>Clear</Button>
                </Group>
            </Group>
            {selected.length > 0 && (
                <Box>
                    <Text fz="sm" fw={600} mb={4}>{selected.length} selected</Text>
                    <Group gap={6} role="list" aria-label="Selected agents">
                        {selected.map(agent => (
                            <Badge key={agent.agentId} role="listitem" variant="light" size="lg" tt="none"
                                   rightSection={<CloseButton size="xs" aria-label={`Remove ${agent.agentName}`}
                                                              onClick={() => toggle(agent)}/>}>
                                {agent.agentName}
                            </Badge>
                        ))}
                    </Group>
                </Box>
            )}
            {renderList()}
        </Stack>
    );
};
