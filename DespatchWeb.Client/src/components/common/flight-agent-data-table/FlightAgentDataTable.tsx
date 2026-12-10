import React from 'react';
import {Stack} from '@mantine/core';
import {type FlightAgentDataTableProps} from './types';
import {useFlightSort} from './useFlightSort';
import {useAgentSort} from './useAgentSort';
import {FlightSection} from './FlightSection';
import {AgentSection} from './AgentSection';

export const FlightAgentDataTable: React.FC<FlightAgentDataTableProps> = (props) => {
    const flightSort = useFlightSort(props.filteredFlightOptions);
    const agentSort = useAgentSort(props.agentOptions);

    return (
        <Stack gap={0} h="100%" bg="var(--mantine-color-body)" style={{overflow: 'hidden'}}>
            {!props.isDeliveryJobType ? <FlightSection {...props} {...flightSort}/> : <AgentSection {...props} {...agentSort}/>}
        </Stack>
    );
};

export default FlightAgentDataTable;
