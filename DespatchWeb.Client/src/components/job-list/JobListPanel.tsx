
import React, {useCallback, useEffect, useEffectEvent, useMemo, useRef, useState} from 'react';
import {Box, Progress, VisuallyHidden} from '@mantine/core';
import {useDebouncedValue, useHotkeys, useLocalStorage, useUncontrolled} from '@mantine/hooks';
import dayjs from 'dayjs';
import {pluralise} from '../../utils/pluralise';
import type {
    DensityMode,
    DispatchJob,
    JobCategory,
    JobListPanelProps,
    JobListSort,
} from '../../types/dispatchJob';
import {JobListStatsHeader} from './JobListStatsHeader';
import {CATEGORY_LABELS, JobListToolbar} from './JobListToolbar';
import {JobListViewOptions} from './JobListViewOptions';
import {JobListColumnEditor} from './JobListColumnEditor';
import {HeaderSlotPortal} from '../common/header-slot/HeaderSlotPortal';
import {JobListTable} from './JobListTable';
import {JobListContextMenu} from './JobListContextMenu';
import {JobListFooter} from './JobListFooter';
import {JobSearchMatchBar} from './JobSearchMatchBar';
import {matchModeLabel, searchNoticeEmptyState} from './jobSearchNotice';
import {getActivePartnerOptions, getPartnerRateForJob, updateJobReadStatus} from '../../api/jobListApi';
import {useJobListData} from '../../hooks/useJobListData';
import {useSpeedColours} from '../../hooks/useJobApi';
import {useSpeedList} from '../../hooks/useRecurringJobsApi';
import {isSpeedColour} from './speedColours';
import {useMultiSelect} from '../../hooks/useMultiSelect';
import {isDone, isInTransit, needsDispatch} from './jobListHelpers';
import {matchesCategory, matchesSearch, sortJobs} from './jobListFiltering';
import {useJobListBulkActions} from './useJobListBulkActions';
import {useJobListColumnPrefs} from './useJobListColumnPrefs';
import {
    jobListStorageKey,
    loadJobListCategory,
    persistJobListCategory,
    toStatusFilter,
} from './jobListPreferences';
import {loadEffectiveAddressFormat, type EffectiveAddressFormat} from './addressFormatPreferences';
import {queryClient, queryKeys} from '../../api/queryClient';
import {getNoteTypes} from '../../api/notesApi';
import {DispatchDialog} from '../dialogs/dispatch-dialog';
import {isAgentScopedSession} from '../dialogs/dispatch-dialog/dispatchSession';
import {RestoreConfirmationDialog} from '../dialogs/restore-confirmation-dialog';

const DEFAULT_STORAGE_PREFIX = 'jobListReact';

// ── Main Component ───────────────────────────────────────────────────

export const JobListPanel: React.FC<JobListPanelProps> = ({
                                                              showToast,
                                                              isUsCustomer,
                                                              appPage,
                                                              onJobSelect,
                                                              selectedJobId: controlledSelectedJobId,
                                                              onSearchChange,
                                                              onCategoryChange,
                                                              onAddStop,
                                                              onJobsLoaded,
                                                              defaultCategory,
                                                              forcedCategory,
                                                              hiddenCategories,
                                                              storagePrefix = DEFAULT_STORAGE_PREFIX,
                                                              fetchConfig,
                                                              hideLoggedInSwitch,
                                                              undeliverableIsDone,
                                                              headerSlot,
                                                              topSlot,
                                                              setUpdateSearchParamsCallback,
                                                              onWidenDates,
                                                              dateEmptyState,
                                                          }) => {
    const getStorageKey = useCallback(
        (suffix: string): string => jobListStorageKey(storagePrefix, suffix),
        [storagePrefix],
    );

    // ── Prefetch note types (cached forever, removes waterfall from job detail) ──
    useEffect(() => {
        void queryClient.prefetchQuery({
            queryKey: queryKeys.notes.types,
            queryFn: ({signal}) => getNoteTypes({signal}),
            staleTime: Infinity,
        });
    }, []);

    // ── React Query data fetching ────────────────────────────────────
    const hookData = useJobListData(fetchConfig);
    const hookDataRef = useRef(hookData);
    hookDataRef.current = hookData;

    const {data: speedColours} = useSpeedColours();
    const {data: speedOptions} = useSpeedList({enabled: !!speedColours && Object.keys(speedColours).length > 0});
    const speedLegend = useMemo(
        () => (speedOptions ?? []).flatMap((s) => {
            const colour = speedColours?.[s.id];
            return isSpeedColour(colour) ? [{id: s.id, name: s.text, colour}] : [];
        }),
        [speedOptions, speedColours],
    );

    const jobs = hookData.jobs;
    const totalCount = hookData.totalCount;

    // ── Notify parent when jobs are loaded (for map sync) ────────────
    useEffect(() => {
        if (onJobsLoaded && jobs.length > 0) {
            onJobsLoaded(jobs);
        }
    }, [jobs, onJobsLoaded]);

    // ── UI State ─────────────────────────────────────────────────────
    const [selectedJobId, setSelectedJobId] = useUncontrolled<number | null>({
        value: controlledSelectedJobId,
        finalValue: null,
    });
    const [selectedCategory, setSelectedCategory] = useState<JobCategory>(
        () => [forcedCategory, loadJobListCategory(storagePrefix), defaultCategory]
            .find((c): c is JobCategory => !!c && !hiddenCategories?.includes(c)) ?? 'all',
    );
    const [searchQuery, setSearchQuery] = useState('');
    const [debouncedRawQuery] = useDebouncedValue(searchQuery, 200);
    // Clearing the box filters immediately; only typing pays the debounce.
    const debouncedSearchQuery = searchQuery ? debouncedRawQuery : '';
    /*
     * Persisted panel preferences. `getInitialValueInEffect: false` throughout —
     * the default defers the read to an effect, which would paint one frame of
     * default widths/order before the saved layout lands. The two non-JSON keys
     * keep their original encodings so preferences saved before this hook
     * arrived still load.
     */
    const [sortState, setSortState] = useLocalStorage<JobListSort>({
        key: getStorageKey('sortState'),
        defaultValue: {column: null, direction: null},
        getInitialValueInEffect: false,
    });
    const [densityMode, setDensityMode] = useLocalStorage<DensityMode>({
        key: getStorageKey('densityMode'),
        defaultValue: 'dense',
        serialize: (value) => value,
        deserialize: (value) => (value as DensityMode) || 'dense',
        getInitialValueInEffect: false,
    });

    // Effective address format: user's own override, else the tenant default,
    // resolved independently per side — a side left undefined (unresolved yet,
    // or neither configured) keeps the legacy hardcoded NZ/US format in JobListTable.
    const [addressFormat, setAddressFormat] = useState<EffectiveAddressFormat | undefined>(undefined);
    useEffect(() => {
        let cancelled = false;
        loadEffectiveAddressFormat().then((format) => {
            if (!cancelled) setAddressFormat(format);
        }).catch((error) => console.error('Failed to load address format preference:', error));
        return () => {
            cancelled = true;
        };
    }, []);
    const [loggedInCouriersOnly, setLoggedInCouriersOnly] = useLocalStorage<boolean>({
        key: getStorageKey('loggedInCouriersOnly'),
        defaultValue: false,
        serialize: (value) => String(value),
        deserialize: (value) => value === 'true',
        getInitialValueInEffect: false,
    });
    const [lastUpdated, setLastUpdated] = useState(() => `Last updated: ${dayjs().format('h:mm A')}`);

    // Context menu state
    const [contextMenuJob, setContextMenuJob] = useState<DispatchJob | null>(null);
    const [contextMenuPos, setContextMenuPos] = useState<{ mouseX: number; mouseY: number } | null>(null);

    const isJobSearchPage = appPage === 3; // AppPage.JobSearch
    const {
        columnWidths, setColumnWidths, setColumnOrder, hiddenColumns, setHiddenColumns,
        columnEditMode, editorColumns, tableColumns,
        handleColumnWidthsChange, handleResetColumns, handleEditColumns, handleDoneEditingColumns,
    } = useJobListColumnPrefs(storagePrefix, isUsCustomer, isJobSearchPage);
    // Live-dispatching affordance: the dispatch job list only, not job search.
    const showLoggedInSwitch = appPage === 1 && !hideLoggedInSwitch; // AppPage.Dispatch
    // Forced off where the switch is hidden, so a stored `true` can't keep
    // filtering the courier search with no UI to clear it.
    const loggedInCouriersOnlyEffective = showLoggedInSwitch && loggedInCouriersOnly;

    // The host page pushes search params into the panel through this callback.
    useEffect(() => {
        if (setUpdateSearchParamsCallback) {
            setUpdateSearchParamsCallback((newParams) => {
                hookDataRef.current.updateParams(newParams);
            });
        }
    }, [setUpdateSearchParamsCallback]);

    // Update category when defaultCategory prop changes. Only an actual change counts —
    // on mount the stored category has already won in the initialiser above, and this
    // effect would otherwise clobber it every time the panel is remounted.
    const previousDefaultCategoryRef = useRef(defaultCategory);
    useEffect(() => {
        if (defaultCategory && defaultCategory !== previousDefaultCategoryRef.current) {
            setSelectedCategory(defaultCategory);
        }
        previousDefaultCategoryRef.current = defaultCategory;
    }, [defaultCategory]);

    // A scope that dictates its own category (the dispatch clear-list) applies it
    // when it changes too, so the panel need not be remounted to pick it up. On
    // mount the initialiser has already applied it, hence the same ref guard.
    const previousForcedCategoryRef = useRef(forcedCategory);
    useEffect(() => {
        if (forcedCategory && forcedCategory !== previousForcedCategoryRef.current) {
            setSelectedCategory(forcedCategory);
        }
        previousForcedCategoryRef.current = forcedCategory;
    }, [forcedCategory]);

    // Update lastUpdated when hook data changes
    useEffect(() => {
        if (hookData && !hookData.isLoading && !hookData.isFetching) {
            setLastUpdated(`Last updated: ${dayjs().format('h:mm A')}`);
        }
    }, [hookData?.isLoading, hookData?.isFetching]);

    // ── Computed: filtered & sorted jobs ─────────────────────────────
    const filteredJobs = useMemo(() => {
        let filtered = jobs;

        // Category filter
        if (selectedCategory !== 'all') {
            filtered = filtered.filter((job) => {
                if (matchesCategory(job, selectedCategory, !!undeliverableIsDone)) return true;
                // Include multipart parents if any children match
                if (job.isParentOrSingle && job._groupChildren?.length) {
                    return job._groupChildren.some((child) => matchesCategory(child, selectedCategory, !!undeliverableIsDone));
                }
                return false;
            });
        }

        // Search filter (skip when the backend handles it via fetchConfig — unless
        // that fetch has no server-side search of its own, e.g. Current Work).
        if (debouncedSearchQuery && fetchConfig.clientSideSearch) {
            filtered = filtered.filter((job) => matchesSearch(job, debouncedSearchQuery));
        }

        // Sort
        filtered = sortJobs(filtered, sortState, isUsCustomer, addressFormat);

        return filtered;
    }, [jobs, selectedCategory, debouncedSearchQuery, sortState, isUsCustomer, addressFormat, fetchConfig, undeliverableIsDone]);

    // ── Computed: stats header ───────────────────────────────────────
    // The header describes the whole list, so the server counts it — before any category filter and
    // across every page, neither of which the loaded rows can answer for. The local pass is the
    // fallback for the lists that push their jobs in rather than fetching them.
    const stats = useMemo(() => {
        if (hookData.statusCounts) return hookData.statusCounts;

        // Counted with the same predicates the tabs filter by, so each number is what its tab shows.
        const statsResult = {total: jobs.length, unassigned: 0, active: 0, transit: 0, done: 0};
        for (const j of jobs) {
            if (needsDispatch(j)) statsResult.unassigned++;
            if (isInTransit(j)) statsResult.transit++;
            if (isDone(j, !!undeliverableIsDone)) statsResult.done++;
        }
        statsResult.active = statsResult.total - statsResult.done;
        return statsResult;
    }, [jobs, hookData.statusCounts, undeliverableIsDone]);

    // ── Related job highlighting ────────────────────────────────────
    const relatedJobIds = useMemo(() => {
        if (!selectedJobId) return new Set<number>();
        const selectedJob = jobs.find((j) => j.id === selectedJobId);
        if (!selectedJob?.relatedJobs?.length) return new Set<number>();
        return new Set(selectedJob.relatedJobs.map((r) => r.id));
    }, [jobs, selectedJobId]);

    // ── Visible jobs (backend controls ordering) ───────────────────
    const visibleJobs = filteredJobs;

    const visibleJobIds = useMemo(() => visibleJobs.map(j => j.id), [visibleJobs]);
    const multiSelect = useMultiSelect(visibleJobIds);

    // Clear multi-select when category or search changes
    const clearSelectionOnFilterChange = useEffectEvent(() => {
        multiSelect.clear();
    });
    useEffect(() => {
        clearSelectionOnFilterChange();
    }, [selectedCategory, searchQuery]);

    // Escape key clears multi-select. The empty tags-to-ignore list keeps the
    // previous document-level reach — Escape works from inside the search box
    // too, which useHotkeys would otherwise skip.
    useHotkeys([['Escape', () => {
        if (multiSelect.selectCount > 0) multiSelect.clear();
    }]], []);

    // ── Handlers ─────────────────────────────────────────────────────

    const handleJobClick = useCallback(
        (job: DispatchJob, event: React.MouseEvent) => {
            const isCtrlOrCmd = event.ctrlKey || event.metaKey;
            const isShift = event.shiftKey;

            if (isCtrlOrCmd || isShift) {
                // If starting multi-select from a plain-clicked job, include it
                if (selectedJobId !== null && multiSelect.selectCount === 0) {
                    multiSelect.toggle(selectedJobId, {
                        ctrlKey: true,
                        metaKey: false,
                        shiftKey: false
                    } as React.MouseEvent);
                }
                // Modifier click → multi-select, don't change detail panel
                multiSelect.toggle(job.id, event);
            } else {
                // Plain click → set detail panel selection
                setSelectedJobId(job.id);
                if (onJobSelect) onJobSelect(job);
                const readStatusJobId = job.isBulkJob ? job.linkedJobId : job.id;
                if (!job.hasBeenRead && !job.isArchived && readStatusJobId != null) {
                    updateJobReadStatus(readStatusJobId, true).then(() => {
                        hookDataRef.current.refresh();
                    });
                }
            }
        },
        [onJobSelect, multiSelect, selectedJobId],
    );

    const handleContextMenu = useCallback(
        (job: DispatchJob, event: React.MouseEvent) => {
            event.preventDefault();
            // If right-clicking an unselected job while multi-select is active (2+), clear multi-select
            if (multiSelect.selectCount >= 2 && !multiSelect.selectedIds.has(job.id)) {
                multiSelect.clear();
            }
            setContextMenuJob(job);
            setContextMenuPos({mouseX: event.clientX, mouseY: event.clientY});
        },
        [multiSelect, multiSelect.selectedIds],
    );

    const handleCloseContextMenu = useCallback(() => {
        setContextMenuJob(null);
        setContextMenuPos(null);
    }, []);

    const handleCategoryChange = useCallback(
        (category: JobCategory) => {
            setSelectedCategory(category);
            persistJobListCategory(storagePrefix, category);
            hookDataRef.current.updateParams({statusFilter: toStatusFilter(category)});
            if (onCategoryChange) onCategoryChange(category);
        },
        [onCategoryChange, storagePrefix],
    );

    const handleSearchChange = useCallback(
        (query: string) => {
            setSearchQuery(query.toLowerCase());
            if (!fetchConfig.clientSideSearch) {
                hookDataRef.current.updateParams({searchText: query || undefined});
            }
            if (onSearchChange) onSearchChange(query);
        },
        [onSearchChange, fetchConfig.clientSideSearch],
    );

    const handleSortChange = useCallback(
        (column: string) => {
            setSortState((prev) => {
                const newDirection: 'asc' | 'desc' = prev.column === column
                    ? (prev.direction === 'asc' ? 'desc' : 'asc')
                    : 'asc';
                return {column, direction: newDirection};
            });
        },
        [setSortState],
    );

    // When sort changes, push it into the data hook's params
    const sortChangeInitRef = useRef(true);
    useEffect(() => {
        if (sortChangeInitRef.current) {
            sortChangeInitRef.current = false;
            return;
        }
        if (sortState.column && sortState.direction) {
            hookDataRef.current.updateSort(sortState.column, sortState.direction);
        }
    }, [sortState.column, sortState.direction]);

    const handleLoggedInCouriersOnlyChange = useCallback((checked: boolean) => {
        setLoggedInCouriersOnly(checked);
    }, [setLoggedInCouriersOnly]);

    const handleDensityModeChange = useCallback((mode: DensityMode) => {
        setDensityMode(mode);
    }, [setDensityMode]);


    const handleRefresh = useCallback(() => {
        hookDataRef.current.refresh();
    }, []);

    const {
        bulkRestoreConfirm, setBulkRestoreConfirm, performBulkRestore,
        handleBulkRestore, handleBulkMarkRead, handleBulkMarkUnread,
        bulkDispatchOpen, closeBulkDispatch, handleBulkDispatchClick,
        handleBulkDispatchCourier, handleBulkSendToPartner, handleJobDispatch,
    } = useJobListBulkActions(jobs, multiSelect, showToast, handleRefresh);


    // Rows exist but the tab hides them all: say so and offer the way out, rather than
    // the generic empty state, which reads as "there is no work".
    const filterEmptyState = useMemo(() => {
        if (selectedCategory === 'all' || debouncedSearchQuery || visibleJobs.length > 0 || stats.total === 0) {
            return undefined;
        }
        if (hookData.isLoading) return undefined;
        const label = CATEGORY_LABELS[selectedCategory];
        return {
            title: `No ${label} jobs`,
            message: `${stats.total} ${pluralise(stats.total, 'job is', 'jobs are')} hidden by the ${label} filter.`,
            actionText: 'Show all',
            onAction: () => handleCategoryChange('all'),
        };
    }, [selectedCategory, debouncedSearchQuery, visibleJobs.length, stats.total, hookData.isLoading, handleCategoryChange]);

    // A job search explains an empty grid (too broad, or matches only outside the dates) ahead of
    // the category-filter explanation, and names how a job-number term matched.
    // The notice carries the term it was searched with, so while a new search runs over held-over
    // results the label still describes the rows on screen.
    const searchNotice = hookData.searchNotice;
    const noticeEmptyState = useMemo(
        () => visibleJobs.length === 0 && !hookData.isFetching
            ? searchNoticeEmptyState(searchNotice, onWidenDates)
            : undefined,
        [visibleJobs.length, hookData.isFetching, searchNotice, onWidenDates],
    );
    // Only when the dates themselves returned nothing; a tab or search hiding the rows explains itself,
    // and a failed fetch says nothing about the dates. A background poll keeps the message steady.
    const datesEmptyState = stats.total === 0 && !debouncedSearchQuery && !hookData.isLoading && !hookData.isError
        ? dateEmptyState
        : undefined;
    const emptyState = noticeEmptyState ?? datesEmptyState ?? filterEmptyState;
    // Mounted for the list's lifetime: a live region announces changes to its text, not its own arrival.
    const emptyAnnouncement = visibleJobs.length === 0 && emptyState ? `${emptyState.title}. ${emptyState.message}` : '';
    const matchLabel = visibleJobs.length > 0 ? matchModeLabel(searchNotice) : null;
    const handleSearchAnywhere = useCallback(
        () => hookDataRef.current.updateParams({job: searchNotice?.jobTerm ?? undefined, forceContains: true, page: 0}),
        [searchNotice?.jobTerm],
    );

    // ── Render ───────────────────────────────────────────────────────

    return (
        <Box
            data-testid="job-list-panel"
            style={{
                display: 'flex',
                flexDirection: 'column',
                height: '100%',
                backgroundColor: 'var(--dd-surface-container)',
                border: '1px solid var(--mantine-color-default-border)',
                borderRadius: 0,
                overflow: 'hidden',
                position: 'relative',
            }}
        >
            {hookData.isFetching && (
                <Progress.Root
                    size="xs"

                    style={{position: 'absolute', top: 0, left: 0, right: 0, zIndex: 1}}
                >
                    <Progress.Section value={100} animated aria-label="Loading jobs"/>
                </Progress.Root>
            )}
            {topSlot}
            <JobListStatsHeader stats={stats} hiddenCategories={hiddenCategories}/>
            {headerSlot && (
                <HeaderSlotPortal slot={headerSlot}>
                    <JobListViewOptions
                        densityMode={densityMode}
                        onDensityModeChange={handleDensityModeChange}
                        onResetColumns={handleResetColumns}
                        onEditColumns={handleEditColumns}
                        loggedInCouriersOnly={loggedInCouriersOnly}
                        onLoggedInCouriersOnlyChange={handleLoggedInCouriersOnlyChange}
                        showLoggedInSwitch={showLoggedInSwitch}
                        headerVariant
                    />
                </HeaderSlotPortal>
            )}
            <JobListToolbar
                selectedCategory={selectedCategory}
                onCategoryChange={handleCategoryChange}
                searchQuery={searchQuery}
                onSearchChange={handleSearchChange}
                loggedInCouriersOnly={loggedInCouriersOnly}
                onLoggedInCouriersOnlyChange={handleLoggedInCouriersOnlyChange}
                densityMode={densityMode}
                onDensityModeChange={handleDensityModeChange}
                onResetColumns={handleResetColumns}
                onEditColumns={handleEditColumns}
                appPage={appPage}
                selectedCount={multiSelect.selectCount}
                onClearSelection={multiSelect.clear}
                onBulkDispatchClick={handleBulkDispatchClick}
                onBulkRestore={handleBulkRestore}
                onBulkMarkRead={handleBulkMarkRead}
                onBulkMarkUnread={handleBulkMarkUnread}
                showLoggedInSwitch={showLoggedInSwitch}
                renderViewOptions={!headerSlot}
                hiddenCategories={hiddenCategories}
            />
            {columnEditMode && (
                <JobListColumnEditor
                    columns={editorColumns}
                    hiddenColumns={hiddenColumns}
                    columnWidths={columnWidths}
                    onOrderChange={setColumnOrder}
                    onHiddenChange={setHiddenColumns}
                    onColumnWidthsChange={setColumnWidths}
                    onReset={handleResetColumns}
                    onDone={handleDoneEditingColumns}
                />
            )}
            {matchLabel && <JobSearchMatchBar label={matchLabel} onSearchAnywhere={handleSearchAnywhere}/>}
            <VisuallyHidden role="status">{emptyAnnouncement}</VisuallyHidden>
            <JobListTable
                speedColours={speedColours}
                speedLegend={speedLegend}
                jobs={visibleJobs}
                selectedJobId={selectedJobId}
                relatedJobIds={relatedJobIds}
                multiSelectedIds={multiSelect.selectedIds}
                onJobClick={handleJobClick}
                onContextMenu={handleContextMenu}
                onJobDispatch={handleJobDispatch}
                sortState={sortState}
                onSortChange={handleSortChange}
                densityMode={densityMode}
                columnWidths={columnWidths}
                onColumnWidthsChange={handleColumnWidthsChange}
                columns={tableColumns}
                isUsCustomer={isUsCustomer}
                addressFormat={addressFormat}
                appPage={appPage}
                isJobSearchPage={isJobSearchPage}
                loggedInCouriersOnly={loggedInCouriersOnlyEffective}
                onLoadMore={hookData.fetchNextPage}
                hasMore={hookData.hasMore}
                isFetchingMore={hookData.isFetchingNextPage}
                emptyState={emptyState}
            />
            <JobListFooter
                displayedCount={visibleJobs.length}
                totalCount={totalCount}
                lastUpdated={lastUpdated}
                isLoadingMore={hookData.isFetchingNextPage}
                allJobsLoaded={!hookData.hasMore && totalCount > 0}
                totalIsCapped={!!searchNotice?.totalIsCapped}
            />
            <JobListContextMenu
                job={contextMenuJob}
                position={contextMenuPos}
                onClose={handleCloseContextMenu}
                appPage={appPage}
                showToast={showToast}
                onRefresh={handleRefresh}
                onAddStop={onAddStop}
                isUsCustomer={isUsCustomer}
            />
            {/* Bulk dispatch dialog — opened by the toolbar's "Dispatch" button. */}
            <DispatchDialog
                open={bulkDispatchOpen}
                mode={{
                    kind: 'bulk',
                    jobs: visibleJobs
                        .filter(j => multiSelect.selectedIds.has(j.id) && !j.isBulkJob)
                        .map(j => ({id: j.id, jobNo: j.jobNo})),
                }}
                initialType="Courier"
                isNetworkPartner={isAgentScopedSession()}
                onClose={closeBulkDispatch}
                onDispatchCourier={handleBulkDispatchCourier}
                onSendToPartner={handleBulkSendToPartner}
                fetchRate={getPartnerRateForJob}
                getPartnerOptions={getActivePartnerOptions}
            />
            {/* Confirm before a restore that reopens a completed job or destroys proof of delivery. */}
            <RestoreConfirmationDialog
                open={bulkRestoreConfirm !== null}
                count={[...multiSelect.selectedIds].filter(id => {
                    const j = jobs.find(x => x.id === id);
                    return j && !j.isArchived && !j.isBulkJob && j.done;
                }).length}
                podImpact={bulkRestoreConfirm ?? undefined}
                onClose={() => setBulkRestoreConfirm(null)}
                onConfirm={async (removeCapturedImages) => {
                    setBulkRestoreConfirm(null);
                    await performBulkRestore(removeCapturedImages);
                }}
            />
        </Box>
    );
};