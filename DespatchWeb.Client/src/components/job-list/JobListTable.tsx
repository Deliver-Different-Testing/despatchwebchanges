/**
 * Job List Table
 *
 * The dispatch job list: sortable headers, resizable columns, density modes,
 * row highlighting and a right-click context-menu trigger.
 *
 * It keeps **raw `<table>` markup** rather than a component tree. The body is
 * virtualised with `@tanstack/react-virtual`, so rows re-render on every scroll
 * frame; all of its styling therefore lives in `JobListTable.module.css` and is
 * selected with `data-*` attributes, with density carried by two CSS custom
 * properties on the table element.
 */

import React, {useCallback, useEffect, useMemo, useRef, useState} from 'react';
import {useVirtualizer} from '@tanstack/react-virtual';
import {ActionIcon, Group, Tooltip} from '@mantine/core';
import {useDisclosure, useInterval} from '@mantine/hooks';
import {Briefcase, ChevronUp, Info} from 'lucide-react';

import {Icon} from '../common/icon/Icon';

import type {DensityMode, DispatchJob, JobListSort} from '../../types/dispatchJob';

import type {EffectiveAddressFormat} from './addressFormatPreferences';

import {useColumnResize} from './useColumnResize';
import type {ColumnDef} from './jobListColumns';

import {JobListLegendDialog, type SpeedLegendEntry} from './JobListLegendDialog';

import {NoData} from '../common/no-data/NoData';
import type {NoDataProps} from '../common/no-data/types';
import classes from './JobListTable.module.css';

import {JobRow} from './JobRow';
import {alignClass, densityVars, hasAssignedCourier} from './jobListTableHelpers';

// ── Component ────────────────────────────────────────────────────────

interface JobListTableProps {
    jobs: DispatchJob[];
    selectedJobId: number | null;
    relatedJobIds: Set<number>;
    multiSelectedIds: Set<number>;
    onJobClick: (job: DispatchJob, event: React.MouseEvent) => void;
    onContextMenu: (job: DispatchJob, event: React.MouseEvent) => void;
    onJobDispatch?: (job: DispatchJob, courierId: number, courierName: string) => void;
    sortState: JobListSort;
    onSortChange: (column: string) => void;
    densityMode: DensityMode;
    columnWidths: Record<string, number>;
    onColumnWidthsChange: (widths: Record<string, number>) => void;
    /** Columns to render, already filtered and ordered by the panel. */
    columns: ColumnDef[];
    isUsCustomer?: boolean;
    addressFormat?: EffectiveAddressFormat;
    appPage?: number;
    isJobSearchPage?: boolean;
    loggedInCouriersOnly?: boolean;
    onLoadMore?: () => void;
    hasMore?: boolean;
    isFetchingMore?: boolean;
    /** Replaces the default empty state — e.g. when the category tab, not the data, emptied the list. */
    /** Speed id → Mantine colour name, for rows of coloured speeds. */
    speedColours?: Record<number, string>;
    /** Coloured speeds with their names, listed in the legend. */
    speedLegend?: SpeedLegendEntry[];
    emptyState?: Pick<NoDataProps, 'title' | 'message' | 'actionText' | 'onAction'>;
}

export const JobListTable: React.FC<JobListTableProps> = ({
                                                              jobs,
                                                              selectedJobId,
                                                              relatedJobIds,
                                                              multiSelectedIds,
                                                              onJobClick,
                                                              onContextMenu,
                                                              onJobDispatch,
                                                              sortState,
                                                              onSortChange,
                                                              densityMode,
                                                              columnWidths,
                                                              onColumnWidthsChange,
                                                              columns,
                                                              isUsCustomer,
                                                              addressFormat,
                                                              appPage,
                                                              loggedInCouriersOnly,
                                                              onLoadMore,
                                                              hasMore,
                                                              isFetchingMore,
                                                              emptyState,
                                                              speedColours,
                                                              speedLegend,
                                                          }) => {
    // Tick every 60s to keep time-dependent late/overdue checks current.
    // Stored as a ref to avoid re-rendering every row — only rows with
    // time-sensitive status (late/urgent) will pick up changes via the
    // parent's useMemo recomputation on the next data refresh.
    const tickRef = useRef(0);
    useInterval(() => {
        tickRef.current++;
    }, 60_000, {autoInvoke: true});

    const [legendOpen, {open: openLegend, close: closeLegend}] = useDisclosure(false);

    const handleSort = useCallback(
        (e: React.MouseEvent<HTMLButtonElement>) => {
            const column = e.currentTarget.dataset.sortColumn;
            if (column) onSortChange(column);
        },
        [onSortChange],
    );

    const renderSortButton = useCallback(
        (col: ColumnDef) => {
            const active = sortState.column === col.key;
            return (
                <button
                    type="button"
                    className={classes.sortButton}
                    onClick={handleSort}
                    data-sort-column={col.key}
                    aria-sort={active ? (sortState.direction === 'desc' ? 'descending' : 'ascending') : undefined}
                >
                    {col.label}
                    <span
                        className={[
                            classes.sortIcon,
                            active ? classes.sortIconActive : '',
                            active && sortState.direction === 'desc' ? classes.sortIconDesc : '',
                        ].filter(Boolean).join(' ')}
                        aria-hidden="true"
                    >
                        <Icon lucide={ChevronUp} size={12}/>
                    </span>
                </button>
            );
        },
        [handleSort, sortState.column, sortState.direction],
    );

    const tableRef = useRef<HTMLDivElement>(null);
    const {handleResizeStart} = useColumnResize({columnWidths, onColumnWidthsChange, tableRef});

    const lastColumnKey = useMemo(() => columns[columns.length - 1]?.key, [columns]);

    // Row height estimate based on density mode
    const estimatedRowHeight = densityMode === 'ultra-dense' ? 28 : densityMode === 'dense' ? 34 : 44;

    // Track newly-appeared job IDs so we can highlight them briefly.
    // Use a ref for previous IDs and only setState when new jobs actually appear.
    const prevJobIdsRef = useRef<Set<number> | null>(null);
    const [newJobIds, setNewJobIds] = useState<Set<number>>(new Set());
    const emptySet = useMemo(() => new Set<number>(), []);

    useEffect(() => {
        const prevIds = prevJobIdsRef.current;
        // Build current ID set
        const currentIds = new Set(jobs.map(j => j.id));

        if (prevIds !== null && prevIds.size > 0) {
            const appeared = new Set<number>();
            for (const id of currentIds) {
                if (!prevIds.has(id)) appeared.add(id);
            }
            if (appeared.size > 0) {
                setNewJobIds(appeared);
                const timer = setTimeout(() => setNewJobIds(emptySet), 2000);
                prevJobIdsRef.current = currentIds;
                return () => clearTimeout(timer);
            }
        }

        prevJobIdsRef.current = currentIds;
    }, [jobs, emptySet]);

    // Also update ref when newJobIds clears (so next refresh has correct baseline)
    useEffect(() => {
        if (newJobIds.size === 0 && prevJobIdsRef.current === null) {
            prevJobIdsRef.current = new Set(jobs.map(j => j.id));
        }
    }, [newJobIds, jobs]);

    // Track jobs that just gained a courier so we can flash a "dispatched" confirmation.
    const prevCourierRef = useRef<Map<number, boolean> | null>(null);
    const [dispatchedJobIds, setDispatchedJobIds] = useState<Set<number>>(new Set());

    useEffect(() => {
        const prevCourier = prevCourierRef.current;
        const currentCourier = new Map(jobs.map(j => [j.id, hasAssignedCourier(j)]));

        if (prevCourier !== null) {
            const justDispatched = new Set<number>();
            for (const [id, has] of currentCourier) {
                if (has && prevCourier.get(id) === false) justDispatched.add(id);
            }
            if (justDispatched.size > 0) {
                setDispatchedJobIds(justDispatched);
                const timer = setTimeout(() => setDispatchedJobIds(emptySet), 1500);
                prevCourierRef.current = currentCourier;
                return () => clearTimeout(timer);
            }
        }

        prevCourierRef.current = currentCourier;
    }, [jobs, emptySet]);

    const scrollContainerRef = useRef<HTMLDivElement>(null);

    const virtualizer = useVirtualizer({
        count: jobs.length,
        getScrollElement: () => scrollContainerRef.current,
        estimateSize: () => estimatedRowHeight,
        overscan: 15,
    });

    const virtualItems = virtualizer.getVirtualItems();

    // Infinite scroll: fetch next page when scrolled near bottom
    useEffect(() => {
        if (!onLoadMore || !hasMore || isFetchingMore) return;
        if (virtualItems.length === 0) return;

        const lastItem = virtualItems[virtualItems.length - 1];
        if (lastItem && lastItem.index >= jobs.length - 10) {
            onLoadMore();
        }
    }, [virtualItems, jobs.length, onLoadMore, hasMore, isFetchingMore]);

    if (jobs.length === 0) {
        return (
            <NoData
                title="No jobs found"
                message="No jobs match the current view."
                icon={<Icon lucide={Briefcase} size={48}/>}
                showAction={!!emptyState?.onAction}
                {...emptyState}
            />
        );
    }

    return (
        <>
            <div
                ref={(node: HTMLDivElement | null) => {
                    scrollContainerRef.current = node;
                    // Also share with column-resize hook
                    (tableRef as React.RefObject<HTMLDivElement | null>).current = node;
                }}
                className={classes.container}
            >
                <table className={classes.table} style={densityVars(densityMode)}>
                    <thead>
                    <tr>
                        {columns.map((col) => (
                            <th
                                key={col.key}
                                data-column-key={col.key}
                                className={[
                                    classes.headerCell,
                                    alignClass(col.align, classes.headerCellRight, classes.headerCellCenter),
                                ].filter(Boolean).join(' ')}
                                style={{width: columnWidths[col.key] ?? col.width, position: 'relative'}}
                            >
                                {col.key === 'priority' ? (
                                    <Group gap={2} wrap="nowrap" justify="center">
                                        <Tooltip label="What do these icons mean?" withArrow>
                                            <ActionIcon
                                                size="sm"
                                                variant="subtle"
                                                color="gray"
                                                onClick={openLegend}
                                                aria-label="Column legend"
                                            >
                                                <Icon lucide={Info} size={16}/>
                                            </ActionIcon>
                                        </Tooltip>
                                    </Group>
                                ) : col.sortable ? (
                                    renderSortButton(col)
                                ) : (
                                    col.label
                                )}
                                {col.key !== lastColumnKey && (
                                    <span
                                        data-testid={`resize-handle-${col.key}`}
                                        onMouseDown={(e) => handleResizeStart(col.key, e)}
                                        className={classes.resizeHandle}
                                    />
                                )}
                            </th>
                        ))}
                    </tr>
                    </thead>
                    <tbody>
                    {/* Spacer row for virtual scroll offset */}
                    {virtualItems.length > 0 && (
                        <tr style={{height: virtualItems[0]?.start ?? 0}}/>
                    )}
                    {virtualItems.map((virtualRow) => {
                        const job = jobs[virtualRow.index];
                        if (!job) return null;
                        return (
                            <JobRow
                                key={job.id}
                                job={job}
                                isSelected={selectedJobId === job.id}
                                isRelated={relatedJobIds.has(job.id)}
                                isMultiSelected={multiSelectedIds.has(job.id)}
                                isNew={newJobIds.has(job.id)}
                                isDispatched={dispatchedJobIds.has(job.id)}
                                columns={columns}
                                densityMode={densityMode}
                                isUsCustomer={isUsCustomer}
                                addressFormat={addressFormat}
                                appPage={appPage}
                                onClick={onJobClick}
                                onContextMenu={onContextMenu}
                                onJobDispatch={onJobDispatch}
                                loggedInCouriersOnly={loggedInCouriersOnly}
                                speedColour={job.speedId != null ? speedColours?.[job.speedId] : undefined}
                            />
                        );
                    })}
                    {/* Spacer row for remaining virtual scroll space */}
                    {virtualItems.length > 0 && (
                        <tr style={{height: virtualizer.getTotalSize() - (virtualItems[virtualItems.length - 1]?.end ?? 0)}}/>
                    )}
                    </tbody>
                </table>
            </div>
            <JobListLegendDialog open={legendOpen} onClose={closeLegend} speeds={speedLegend}/>
        </>
    );
};
