import React from 'react';
import {Box, Text, Tooltip} from '@mantine/core';
import {TriangleAlert} from 'lucide-react';
import {Icon} from '../common/icon/Icon';
import {isAgentScopedSession} from '../dialogs/dispatch-dialog/dispatchSession';
import {ACTION_BUTTON_COMPACT_HEIGHT} from '../common/action-button';
import type {DensityMode, DispatchJob} from '../../types/dispatchJob';
import {addressesDisagree, staleAddressSummary} from '../../utils/addressAgreement';
import dayjs from 'dayjs';
import {
    formatMins,
    formatShortDate,
    getIanaTimezone,
    getTenantTimezone,
    getTimezoneAbbreviation
} from '../../utils/dateUtils';
import type {ColumnDef} from './jobListColumns';
import {isChilledJob, isMultiPartJob, JOB_STATUS, priorityKey} from './jobListHelpers';
import {isSpeedColour} from './speedColours';
import {FLIGHT_INDICATORS, INDICATORS, renderTableIndicator} from './jobListIndicators';
import {resolvedStatusId} from '../../utils/jobStatus';

// ── Helpers ──────────────────────────────────────────────────────────

// A job carries its delivery address twice - the free-text copy the driver app reads and the
// structured lines this grid composes. An upstream edit that only lands on the free-text copy
// leaves this column showing the previous destination, so mark the cell rather than show it plain.
export function StaleDeliveryAddressMarker({job}: {job: DispatchJob}) {
    if (!addressesDisagree(job.toAddress, job.deliveryAddress?.fullAddress)) return null;

    return (
        <Tooltip
            withArrow
            multiline
            w={320}
            label={staleAddressSummary(job.toAddress)}
        >
            <Box component="span" data-testid="stale-delivery-address" style={{display: 'inline-flex', verticalAlign: 'text-bottom', marginRight: 4}}>
                <Icon lucide={TriangleAlert} size={13} color="var(--dd-indicator-warning)" aria-label="Delivery address may be out of date"/>
            </Box>
        </Tooltip>
    );
}

export function getCourierName(job: DispatchJob): string {
    return job.courierData?.courierName || job.assignedCourier?.text || '';
}

export function getCourierCode(job: DispatchJob): string {
    return job.courierData?.courier || '';
}

export function hasAssignedCourier(job: DispatchJob): boolean {
    return !!(job.assignedCourier || job.courier);
}

/** A signed-in network partner only sees its own jobs, so naming the partner on each is noise. */
export function getNetworkPartnerName(job: DispatchJob): string | null {
    return isAgentScopedSession() ? null : (job.networkPartnerName || null);
}

export function PartnerSubLine({job}: {job: DispatchJob}) {
    const partnerName = getNetworkPartnerName(job);
    if (!partnerName) return null;
    return (
        <Text size="xs" c="dimmed" lh={1.2} truncate>
            {`via ${partnerName}`}
        </Text>
    );
}

// Timezone abbreviation — computed once per render
let _cachedTimezoneShort: string | null = null;

export function getTimeZoneShort(): string {
    if (_cachedTimezoneShort === null) {
        const tz = getTenantTimezone();
        const iana = getIanaTimezone(tz);
        _cachedTimezoneShort = getTimezoneAbbreviation(iana);
    }
    return _cachedTimezoneShort;
}

export function getFlightIcon(job: DispatchJob): React.ReactNode {
    if (!job.jobNo) return renderTableIndicator(FLIGHT_INDICATORS.unknown);
    switch (job.jobNo.toString().slice(-1)) {
        case '1':
            return renderTableIndicator(FLIGHT_INDICATORS.pickup);
        case '2':
            return renderTableIndicator(FLIGHT_INDICATORS.job);
        case '3':
            return renderTableIndicator(FLIGHT_INDICATORS.delivery);
        default:
            return renderTableIndicator(FLIGHT_INDICATORS.unknown);
    }
}

// Date column: short date only (e.g., "DD/MMM" or "MMM/DD") — matches AngularJS _deliveryDateString
export function formatJobDate(booked: dayjs.Dayjs | undefined): string {
    if (!booked) return '';
    // booked is already a Dayjs; formatShortDate detects this and no-ops the clone,
    // so passing it through directly avoids an extra dayjs() wrap per row.
    return formatShortDate(booked);
}

// Time column: HH:mm + timezone — matches AngularJS _deliveryTimeString + timeZoneShort
export function formatJobTime(booked: dayjs.Dayjs | undefined, jobTz?: string): string {
    if (!booked) return '';
    const time = formatMins(booked);
    const tz = jobTz ?? getTimeZoneShort();
    return tz ? `${time} ${tz}` : time;
}

// ── Row appearance ───────────────────────────────────────────────────

export type RowVariant = 'selected' | 'related' | 'direct-chilled' | 'direct' | 'chilled' | 'speed' | 'multipart' | 'child' | undefined;

/**
 * The row's category, in precedence order — the first match wins. Multi-select
 * and unread are *additive* and ride on their own attributes, so they can
 * overlay whichever category applies.
 */
export function getRowVariant(job: DispatchJob, isSelected: boolean, isRelated: boolean, speedColour?: string): RowVariant {
    if (isSelected) return 'selected';
    if (isRelated) return 'related';

    const isDirect = !!job.direct;
    const isChilled = isChilledJob(job);
    if (isDirect && isChilled) return 'direct-chilled';
    if (isDirect) return 'direct';
    if (isChilled) return 'chilled';
    if (isSpeedColour(speedColour)) return 'speed';
    if (isMultiPartJob(job)) return 'multipart';
    if (!job.isParentOrSingle && !!job.parentId) return 'child';
    return undefined;
}

/** Cell padding and font size per density mode, as the CSS module's two custom properties. */
export function densityVars(densityMode: DensityMode): React.CSSProperties {
    const py = densityMode === 'ultra-dense' ? '0px' : densityMode === 'dense' ? '2px' : '6px';
    const fz = densityMode === 'ultra-dense' ? '0.75rem' : '0.8125rem';
    return {'--jl-cell-py': py, '--jl-cell-fz': fz} as React.CSSProperties;
}

/**
 * The Assign *hit target* fills its cell instead of floating in it: it paints
 * the whole row band — the compact control plus the cell padding above and
 * below — and the whole column, then hands that padding straight back as a
 * negative block margin. So the *painted* box grows with density while the
 * *layout* box stays the compact band, and row height is unchanged in all
 * three modes (the chip is what sets it — see `ACTION_BUTTON_COMPACT_HEIGHT`).
 *
 * Filling is the point rather than a side effect: this is the empty state of
 * the courier picker, and clicking it swaps a `SearchSelect` into the same
 * cell. Matching that footprint means the swap is a fill, not a jump, and the
 * hit target stays the whole row band the dispatcher is aiming at anyway —
 * even though the visible chip inside it is only as wide as its label.
 */
export const ASSIGN_FILL_STYLE = {
    height: `calc(${ACTION_BUTTON_COMPACT_HEIGHT}px + 2 * var(--jl-cell-py))`,
    marginBlock: 'calc(-1 * var(--jl-cell-py))',
    display: 'flex',
    alignItems: 'center',
    width: '100%',
    cursor: 'pointer',
} as React.CSSProperties;

export function alignClass(align: ColumnDef['align'], right: string | undefined, center: string | undefined): string | undefined {
    if (align === 'right') return right;
    if (align === 'center') return center;
    return undefined;
}

// The marker and the column's sort order come from the same branch chain
// (`priorityKey` in ./jobListHelpers), so the icons an operator sees grouped are
// exactly what a priority sort groups. The dots mirror the top stats-header
// categories: red = Urgent, amber = In Transit, green = Done, blue = Active.
// Keep the labels in sync with the legend via ./jobListIndicators.
export function getPriorityIndicator(job: DispatchJob): React.ReactNode {
    const key = priorityKey(job);
    if (key === 'flight') return getFlightIcon(job);
    if (key === 'none') return null;
    return renderTableIndicator(INDICATORS[key]);
}

export function getStatusBadgeColor(job: DispatchJob): string {
    // Keyed off the resolved status so the badge colour can never contradict its label — a voided
    // row whose statusId was moved back to New used to render as a live job.
    switch (resolvedStatusId(job)) {
        case JOB_STATUS.Void:
            return 'red';
        case JOB_STATUS.Completed:
            return 'green';
        case JOB_STATUS.Warning:
        case JOB_STATUS.LatePickup:
        case JOB_STATUS.LateDelivery:
            return 'orange';
        case JOB_STATUS.Rejected:
        case JOB_STATUS.Missing:
            return 'red';
        case JOB_STATUS.Dispatched:
        case JOB_STATUS.Accepted:
        case JOB_STATUS.PickedUp:
        case JOB_STATUS.InTransit:
            return 'reflex';
        default:
            return 'gray';
    }
}
