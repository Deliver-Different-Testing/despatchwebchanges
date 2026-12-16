import React from 'react';
import {Button, Group, Stack, Table, Text} from '@mantine/core';
import {HardHat, Info, MessageSquareReply, Plus, Send, UserSearch} from 'lucide-react';

import {Icon} from '../icon/Icon';
import {SortableTh} from '../data-table';

import {NoData} from '../no-data/NoData';
import {ComplianceBadge} from '../compliance-badge/ComplianceBadge';
import {type FlightAgentDataTableProps} from './types';

import {openAgentInfoDialog} from '../../dialogs/agent-info-dialog';
import {formatCurrency} from '../../../utils/currencyUtils';
import {type AgentSortState} from './useAgentSort';
import {} from './tableUtils';
import {CompactTable, LoadingIndicator, RowActionButton} from './TablePrimitives';

export const AgentSection: React.FC<FlightAgentDataTableProps & AgentSortState> = ({
    agentsLoading,
    agentMessage,
    showNoAgentJobSelectedMessage,
    showJobHasAssignedAgentMessage,
    showNotDeliveryJobMessage,
    showNoAgentsAvailableMessage,
    showAgentList,
    agentQuoteCounts,
    onAddAgentToJob,
    onSendQuoteRequest,
    onOpenAgentQuotes,
    onOpenAgentSearchDialog,
    onOpenRecoveryAgentDialog,
    isUsCustomer,
    agentSortKey,
    agentSortDirection,
    sortedAgents,
    handleAgentSort,
}) => {
    if (agentsLoading) {
        return <LoadingIndicator/>;
    }

    if (showNoAgentJobSelectedMessage) {
        return (
            <NoData
                title="No job selected"
                message="Select a job to see agent options"
                icon={<Icon lucide={HardHat}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showJobHasAssignedAgentMessage) {
        return (
            <NoData
                title="Agent already assigned"
                message="An agent has already been assigned to this job. This can be found in the job details widget."
                icon={<Icon lucide={HardHat}/>}
                showAction={true}
                actionText="Manage recovery agents"
                onAction={onOpenRecoveryAgentDialog}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showNotDeliveryJobMessage) {
        return (
            <NoData
                title="Not a delivery job"
                message="Agent information is not applicable for this job. This section is only relevant for delivery jobs."
                icon={<Icon lucide={HardHat}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showNoAgentsAvailableMessage) {
        return (
            <NoData
                title="No agents found"
                message={agentMessage || "No agents match the specified criteria."}
                icon={<Icon lucide={HardHat}/>}
                showAction={false}
                isUsCustomer={isUsCustomer}
            />
        );
    }

    if (showAgentList) {
        return (
            <Stack gap={0} h="100%">
                {/* Header with search button - compact */}
                <Group
                    p={4}
                    justify="flex-end"
                    style={{borderBottom: '1px solid var(--mantine-color-default-border)'}}
                >
                    <Button
                        variant="filled"
                        size="compact-sm"
                        leftSection={<Icon lucide={UserSearch} size={16}/>}
                        onClick={onOpenAgentSearchDialog}
                        fz={11}
                    >
                        Search agents
                    </Button>
                </Group>

                {/* Agent table - compact */}
                <CompactTable>
                    <Table.Thead>
                        <Table.Tr>
                            <SortableTh
                                active={agentSortKey === 'agentName'}
                                direction={agentSortKey === 'agentName' ? agentSortDirection : 'asc'}
                                onSort={() => handleAgentSort('agentName')}
                            >
                                Agent
                            </SortableTh>
                            <SortableTh
                                active={agentSortKey === 'agentRate'}
                                direction={agentSortKey === 'agentRate' ? agentSortDirection : 'asc'}
                                onSort={() => handleAgentSort('agentRate')}
                            >
                                Rate
                            </SortableTh>
                            <SortableTh
                                active={agentSortKey === 'agentRanking'}
                                direction={agentSortKey === 'agentRanking' ? agentSortDirection : 'asc'}
                                onSort={() => handleAgentSort('agentRanking')}
                            >
                                Rank
                            </SortableTh>
                            <SortableTh
                                active={agentSortKey === 'agentNotes'}
                                direction={agentSortKey === 'agentNotes' ? agentSortDirection : 'asc'}
                                onSort={() => handleAgentSort('agentNotes')}
                            >
                                Notes
                            </SortableTh>
                            <SortableTh sortable={false}>Act</SortableTh>
                        </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                        {sortedAgents.map((agent) => (
                            <Table.Tr key={agent.agentId}>
                                <Table.Td>
                                    <Stack gap={2} align="flex-start">
                                        <Text fz={11} fw={500}>
                                            {agent.agentName}
                                        </Text>
                                        {agent.badge && <ComplianceBadge badge={agent.badge}/>}
                                        {!!agentQuoteCounts?.[agent.agentId] && (
                                            <Button
                                                variant="light"
                                                size="compact-xs"
                                                leftSection={<Icon lucide={MessageSquareReply} size={12}/>}
                                                onClick={onOpenAgentQuotes}
                                            >
                                                {agentQuoteCounts[agent.agentId]} {agentQuoteCounts[agent.agentId] === 1 ? 'quote' : 'quotes'}
                                            </Button>
                                        )}
                                    </Stack>
                                </Table.Td>
                                <Table.Td>
                                    <Text fz={11} fw={600}>
                                        {formatCurrency(agent.agentRate)}
                                    </Text>
                                </Table.Td>
                                <Table.Td>
                                    <Text fz={11}>{agent.agentRanking}</Text>
                                </Table.Td>
                                <Table.Td>
                                    <Text fz={10} maw={120} truncate>
                                        {agent.agentNotes || '-'}
                                    </Text>
                                </Table.Td>
                                <Table.Td>
                                    <Group gap={0} wrap="nowrap">
                                        <RowActionButton
                                            icon={<Icon lucide={Plus} size={16}/>}
                                            tooltip="Assign job"
                                            onClick={() => onAddAgentToJob(agent)}
                                        />
                                        <RowActionButton
                                            icon={<Icon lucide={Send} size={16}/>}
                                            tooltip="Request quotes"
                                            onClick={() => onSendQuoteRequest(agent)}
                                        />
                                        <RowActionButton
                                            icon={<Icon lucide={Info} size={16}/>}
                                            tooltip="More info"
                                            onClick={() => openAgentInfoDialog({agentId: agent.agentId})}
                                        />
                                    </Group>
                                </Table.Td>
                            </Table.Tr>
                        ))}
                    </Table.Tbody>
                </CompactTable>
            </Stack>
        );
    }

    return null;
};
