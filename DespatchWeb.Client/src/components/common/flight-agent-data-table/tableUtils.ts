import dayjs from 'dayjs';

export type SortDirection = 'asc' | 'desc';
export type FlightSortKey =
    'airline'
    | 'flightNumber'
    | 'departureTime'
    | 'arrivalTime'
    | 'elapsedTime'
    | 'stops'
    | 'amount'
    | 'aircraft';
export type AgentSortKey = 'agentName' | 'agentRate' | 'agentRanking' | 'agentNotes';

// Airline identity is carried by the code/name text, not a per-carrier hue —
// a muted, uniform chip reads as professional data, not a rainbow of brand marks.
export const AIRLINE_CHIP_COLORS = {
    bg: 'var(--mantine-color-default)',
    text: 'var(--mantine-color-text)',
    border: 'var(--mantine-color-default-border)',
};


export const formatDateTime = (time: dayjs.Dayjs | string | undefined): string => {
    if (!time) return '--';
    const dayjsTime = dayjs.isDayjs(time) ? time : dayjs(time);
    if (!dayjsTime.isValid()) return '--';
    return dayjsTime.format('MM/DD HH:mm');
};
