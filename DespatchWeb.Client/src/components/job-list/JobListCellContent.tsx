import React from 'react';
import {Badge, Box, Group, Text, Tooltip} from '@mantine/core';
import {CalendarX, Zap} from 'lucide-react';
import {Icon} from '../common/icon/Icon';
import type {DispatchJob} from '../../types/dispatchJob';
import {AppPage} from '../../types/dispatchJob';
import {
    formatAddressLines,
    getDeliveryAddressNz,
    getDeliveryAddressUs,
    getDeliveryCityState,
    getPickupAddressNz,
    getPickupAddressUs,
    getPickupCityState,
} from './jobAddressFormat';
import type {EffectiveAddressFormat} from './addressFormatPreferences';
import {isLateForDelivery, isLateForPickup} from './jobListHelpers';
import classes from './JobListTable.module.css';
import {resolvedStatusLabel} from '../../utils/jobStatus';
import {StaleDeliveryAddressMarker, formatJobDate, formatJobTime, getNetworkPartnerName, getPriorityIndicator, getStatusBadgeColor, hasAssignedCourier} from './jobListTableHelpers';
import {CourierCell} from './CourierCell';

// ── Cell Content ─────────────────────────────────────────────────────

export const CellContent: React.FC<{
    col: string;
    job: DispatchJob;
    isUltraDense: boolean;
    isUsCustomer?: boolean;
    addressFormat?: EffectiveAddressFormat;
    appPage?: number;
    onJobDispatch?: (job: DispatchJob, courierId: number, courierName: string) => void;
    loggedInCouriersOnly?: boolean
}> = React.memo(({
                     col,
                     job,
                     isUltraDense,
                     isUsCustomer,
                     addressFormat,
                     appPage,
                     onJobDispatch,
                     loggedInCouriersOnly,
                 }) => {
    switch (col) {
        case 'priority':
            return <>{getPriorityIndicator(job)}</>;
        case 'date':
            return <>{formatJobDate(job.booked)}</>;
        case 'time':
            return <>{formatJobTime(job.booked, job._pickUpTimeZoneStr)}</>;
        case 'speed':
            return <>{(job.speed || '')}</>;
        case 'isArchived':
            return <>{job.isArchived ? 'Yes' : 'No'}</>;
        case 'vehicle':
            return <>{(job.vehicle?.text || '')}</>;
        case 'jobNo':
            return (
                <>
                    <Text component="span" fw="inherit" fz="inherit" style={{display: 'inline-flex', alignItems: 'center'}}>
                        {job.jobNo}
                        {job.outsideDateRange && (
                            <Tooltip label="Outside your dates. Shown because you searched this exact job number." withArrow>
                                <Box component="span" ml={4} style={{display: 'inline-flex'}} aria-label="Outside your dates" data-testid="outside-date-range">
                                    <Icon lucide={CalendarX} size={14} color="var(--mantine-color-dimmed)"/>
                                </Box>
                            </Tooltip>
                        )}
                        {job.direct && (
                            <Tooltip label="Direct" withArrow>
                                <Box component="span" ml={4} style={{display: 'inline-flex'}}>
                                    <Icon lucide={Zap} size={14} color="var(--dd-indicator-warning)"/>
                                </Box>
                            </Tooltip>
                        )}
                    </Text>
                    {isUsCustomer && job.clientName && (
                        <Text size="xs" c="dimmed" lh={1.2} truncate>
                            {job.clientName}
                        </Text>
                    )}
                </>
            );
        case 'client':
            return <>{job.client || ''}</>;
        case 'refA':
            return <>{job.refA || ''}</>;
        case 'pickup':
            if (addressFormat?.pickup) {
                const [line1, line2] = formatAddressLines(job.pickupAddress, addressFormat.pickup, job.from);
                return (
                    <>
                        <Text fz="inherit" truncate>{line1}</Text>
                        {line2 && (
                            <Text size="xs" c="dimmed" lh={1.2} truncate>{line2}</Text>
                        )}
                    </>
                );
            }
            if (isUsCustomer) {
                return (
                    <>
                        <Text fz="inherit" truncate>{getPickupAddressUs(job)}</Text>
                        {getPickupCityState(job) && (
                            <Text size="xs" c="dimmed" lh={1.2} truncate>
                                {getPickupCityState(job)}
                            </Text>
                        )}
                    </>
                );
            }
            return <>{getPickupAddressNz(job)}</>;
        case 'delivery':
            if (addressFormat?.delivery) {
                const [line1, line2] = formatAddressLines(job.deliveryAddress, addressFormat.delivery, job.toAddress);
                return (
                    <>
                        <Text fz="inherit" truncate>
                            <StaleDeliveryAddressMarker job={job}/>
                            {line1}
                        </Text>
                        {line2 && (
                            <Text size="xs" c="dimmed" lh={1.2} truncate>{line2}</Text>
                        )}
                    </>
                );
            }
            if (isUsCustomer) {
                return (
                    <>
                        <Text fz="inherit" truncate>
                            <StaleDeliveryAddressMarker job={job}/>
                            {getDeliveryAddressUs(job)}
                        </Text>
                        {getDeliveryCityState(job) && (
                            <Text size="xs" c="dimmed" lh={1.2} truncate>
                                {getDeliveryCityState(job)}
                            </Text>
                        )}
                    </>
                );
            }
            return (
                <>
                    <StaleDeliveryAddressMarker job={job}/>
                    {getDeliveryAddressNz(job)}
                </>
            );
        case 'courier': {
            // Flight assignment — show flight number, no Assign button
            if (job.assignedFlight) {
                return (
                    <Text fz="inherit" truncate>
                        {job.assignedFlight.flightNumber}
                    </Text>
                );
            }
            // Sent to DFRNT partner — show partner name, no Assign button
            if (job.sentToPartnerName) {
                return (
                    <Text fz="inherit" truncate>
                        {job.sentToPartnerName}
                    </Text>
                );
            }
            // Agent assignment — show agent name, no Assign button
            if (job.assignedAgent) {
                return (
                    <Text fz="inherit" truncate>
                        {job.assignedAgent.agentName}
                    </Text>
                );
            }
            // Network partner holds the job but hasn't dispatched its own driver yet
            const partnerName = getNetworkPartnerName(job);
            if (partnerName && !hasAssignedCourier(job)) {
                return (
                    <Text fz="inherit" truncate>
                        {`NP · ${partnerName}`}
                    </Text>
                );
            }
            // Courier assignment / inline dispatch
            const allowDispatch = appPage === AppPage.Dispatch
                || appPage === AppPage.JobSearch
                || appPage === AppPage.Domestic;
            return (
                <CourierCell
                    job={job}
                    isUsCustomer={isUsCustomer}
                    onDispatch={onJobDispatch}
                    allowDispatch={allowDispatch}
                    loggedInCouriersOnly={loggedInCouriersOnly}
                />
            );
        }
        case 'remaining': {
            const remain = job.remain;
            if (remain === undefined || remain === null) return <>-</>;
            const lateForPickup = isLateForPickup(job);
            const lateForDelivery = isLateForDelivery(job);
            const overdue = remain < 0;
            const lateLabel = lateForPickup ? 'LP' : lateForDelivery ? 'LD' : null;
            return (
                <Group gap={4} justify="flex-end" wrap="nowrap">
                    <Text
                        component="span"
                        fz="inherit"
                        c={overdue ? 'var(--dd-indicator-error)' : undefined}
                        fw={overdue ? 600 : 'inherit'}
                    >
                        {remain}
                    </Text>
                    {lateLabel && (
                        <span
                            className={[
                                classes.lateBadge,
                                lateForPickup ? classes.lateBadgePickup : classes.lateBadgeDelivery,
                            ].join(' ')}
                        >
                            {lateLabel}
                        </span>
                    )}
                </Group>
            );
        }
        case 'status': {
            const statusText = resolvedStatusLabel(job);
            if (isUltraDense) {
                return <>{statusText.charAt(0).toUpperCase()}</>;
            }
            return (
                <Badge size="sm" variant="light" color={getStatusBadgeColor(job)}>
                    {statusText}
                </Badge>
            );
        }
        default:
            return null;
    }
});
CellContent.displayName = 'CellContent';
export const MemoizedCellContent = CellContent;
