import {getSession} from '../../../api/session';
import React, {useEffect, useEffectEvent, useMemo, useRef, useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {Box, Group, Stack, Text} from '@mantine/core';
import {useDisclosure} from '@mantine/hooks';
import type {Dayjs} from 'dayjs';
import {AppPage} from '../../../types/dispatchJob';
import type {DispatchJob, FetchConfig, JobCategory, JobListSearchParams} from '../../../types/dispatchJob';
import type {ShowToastFn} from '../../../services/toastService';
import {fetchCurrentWorkJobs} from '../../../api/jobSearchApi';
import {fetchDriverWorkOverview} from '../../../api/courierApi';
import {queryKeys} from '../../../api/queryClient';
import {JobListPanel} from '../../../components/job-list/JobListPanel';
import {CurrentWorkAllDrivers, type IDriverWorkOverview} from '../../../components/common/current-work-all-drivers';
import {IconTruck} from '@tabler/icons-react';
import {UserSearch} from 'lucide-react';
import {Icon} from '../../../components/common/icon/Icon';
import {NoData} from '../../../components/common/no-data/NoData';
import {CourierSearchField} from './CourierSearchField';
import {HeaderActionIcon, PANEL_CONTROL_GLYPH_SIZE} from '../../../components/common/panel-controls';
import {SegmentedToggle} from '../../../components/common/segmented-toggle';
import {TruckLoadingStatusDialog} from './TruckLoadingStatusDialog';
import {HeaderSlotPortal} from '../../../components/common/header-slot/HeaderSlotPortal';
import type {CourierSuggestion} from '../../../types';
import {formatCourierDisplayLabel, type CourierDisplayMode} from '../lib/courierDisplayMode';

type Mode = 'overview' | 'active' | 'detail';

// Every job here is on the focused driver, so Unassigned can never match.
const CURRENT_WORK_HIDDEN_CATEGORIES: readonly JobCategory[] = ['needs-dispatch'];

/**
 * The drill-down focus (which driver the panel is showing) lives in local state,
 * but the panel is remounted whenever the dispatch shell re-keys its box layout
 * (e.g. a background remote-layout sync bumps `layoutVersion`). Persisting the
 * focus to sessionStorage keeps a manually-picked driver from snapping back to
 * the selected job's courier across those remounts. `appliedSelection` records
 * the job selection we last drilled in for, so a remount replaying the same
 * selection doesn't override a more-recent manual pick — while a click on any
 * other job, even one for a driver focused earlier, still drills in.
 */
interface CurrentWorkFocus {
    courierId?: number;
    mode: Mode;
    pickedCourierName?: string;
    pickedCourierNumber?: string;
    appliedSelection?: string;
}

const focusStorageKey = (): string => `dispatchCurrentWorkFocus_${getSession().contactId}`;

function readFocus(): CurrentWorkFocus | null {
    try {
        const saved = sessionStorage.getItem(focusStorageKey());
        return saved ? (JSON.parse(saved) as CurrentWorkFocus) : null;
    } catch {
        return null;
    }
}

function writeFocus(focus: CurrentWorkFocus): void {
    try {
        sessionStorage.setItem(focusStorageKey(), JSON.stringify(focus));
    } catch {
        /* ignore */
    }
}

// The focused-driver segment carries the courier name, so cap its width and
// ellipsize rather than letting a long name stretch the header.
const detailSegmentStyle: React.CSSProperties = {
    maxWidth: 180,
    display: 'block',
    whiteSpace: 'nowrap',
    overflow: 'hidden',
    textOverflow: 'ellipsis',
};

export interface CurrentWorkBoxProps {
    isUsCustomer: boolean;
    showToast: ShowToastFn;
    /** Auto-refresh interval in ms (React Query refetchInterval); false/undefined = off. */
    refetchIntervalMs?: number | false;
    /** Page-level date filter start — the current work list follows it like the other lists. */
    startDate: Dayjs;
    /** Page-level date filter end — caps the current work window at this day. */
    endDate: Dayjs;
    /**
     * The page's selected job (`null` for none): drills into its courier, and is
     * highlighted here when it is in this driver's list.
     */
    selectedJobId?: number | null;
    /** Courier id derived from the currently selected job, if any. */
    selectedJobCourierId?: number;
    /** Display name for the selected job's courier (shown in the breadcrumb). */
    selectedJobCourierName?: string;
    /** Courier number for the selected job's courier, if known (shown in the breadcrumb). */
    selectedJobCourierNumber?: string;
    /** How much courier info to show in the breadcrumb once a courier is focused. */
    courierDisplayMode?: CourierDisplayMode;
    onJobSelect?: (job: DispatchJob) => void;
    /** Card header DOM node; the breadcrumb + truck button portal into it. */
    headerSlot?: HTMLElement | null;
}

/**
 * "Current work" panel for the React dispatch page. Mirrors the AngularJS
 * home `currentWork` partial:
 *   - US tenants browse an "All drivers" overview (job counts) and drill into a
 *     single driver's job list; a breadcrumb back-link returns to the overview.
 *   - Other tenants pick a courier via search and see their job list directly.
 * The focused courier is also seeded from the currently selected job.
 *
 * Reuses the existing `CurrentWorkAllDrivers` overview and the shared
 * `JobListPanel` (driven by React Query via fetchConfig) rather than the
 * AngularJS data-push bridge.
 */
export const CurrentWorkBox: React.FC<CurrentWorkBoxProps> = ({
    isUsCustomer,
    showToast,
    refetchIntervalMs = false,
    startDate,
    endDate,
    selectedJobId,
    selectedJobCourierId,
    selectedJobCourierName,
    selectedJobCourierNumber,
    courierDisplayMode = 'name',
    onJobSelect,
    headerSlot,
}) => {
    // Restore the drill-down focus so a box-layout remount doesn't reset it.
    const restoredFocus = useMemo(readFocus, []);
    const [courierId, setCourierId] = useState<number | undefined>(
        restoredFocus?.courierId ?? selectedJobCourierId,
    );
    // US tenants land on the overview; everyone else goes straight to the job list.
    const [mode, setMode] = useState<Mode>(
        restoredFocus?.mode ?? ((isUsCustomer && !selectedJobCourierId) ? 'overview' : 'detail'),
    );
    // Name and number of the focused courier, remembered when it is focused so the label still names
    // them after the page selection moves to a job they aren't on (e.g. an unassigned one). A manual
    // pick (overview drill-in or search) never carries a number.
    const [pickedCourierName, setPickedCourierName] = useState<string | undefined>(
        restoredFocus?.pickedCourierName,
    );
    const [pickedCourierNumber, setPickedCourierNumber] = useState<string | undefined>(
        restoredFocus?.pickedCourierNumber,
    );
    // Last job selection we drilled in for; survives remounts via restore so a
    // replayed selection can't clobber a newer manual pick.
    const appliedSelectionRef = useRef<string | undefined>(restoredFocus?.appliedSelection);

    const persistFocus = (next: Partial<CurrentWorkFocus>) => {
        writeFocus({
            courierId,
            mode,
            pickedCourierName,
            pickedCourierNumber,
            appliedSelection: appliedSelectionRef.current,
            ...next,
        });
    };

    // While the focused courier is the selected job's, its live details win (they can load after the id).
    const focusIsSelectedCourier = courierId !== undefined && courierId === selectedJobCourierId;
    const courierName = (focusIsSelectedCourier ? selectedJobCourierName : undefined) ?? pickedCourierName;
    const courierNumber = (focusIsSelectedCourier ? selectedJobCourierNumber : undefined) ?? pickedCourierNumber;
    // Remember details that arrive after the drill-in, or the label loses them once the selection moves on.
    // Declared before the drill-in effect so, when both run in one commit, the drill-in's full write lands last
    // rather than this one re-persisting the pre-drill-in mode and courier.
    const rememberCourierDetails = useEffectEvent(() => {
        if (!focusIsSelectedCourier) return;
        const name = selectedJobCourierName ?? pickedCourierName;
        const number = selectedJobCourierNumber ?? pickedCourierNumber;
        if (name === pickedCourierName && number === pickedCourierNumber) return;
        setPickedCourierName(name);
        setPickedCourierNumber(number);
        persistFocus({pickedCourierName: name, pickedCourierNumber: number});
    });
    useEffect(() => {
        rememberCourierDetails();
    }, [focusIsSelectedCourier, selectedJobCourierName, selectedJobCourierNumber]);

    // Selecting a job elsewhere on the page drills into that job's courier here
    // (matches V1 selectJob → getCurrentJobs(job.courierData.courierId)). Keyed on the
    // job as well as its courier: keying on the courier alone ignored a click on another
    // job for a driver drilled into earlier, once the dispatcher had moved off them.
    const selection = selectedJobCourierId ? `${selectedJobId ?? ''}:${selectedJobCourierId}` : undefined;
    const applyJobSelection = useEffectEvent(() => {
        if (selectedJobCourierId && selection !== appliedSelectionRef.current) {
            appliedSelectionRef.current = selection;
            setCourierId(selectedJobCourierId);
            setMode('detail');
            setPickedCourierName(selectedJobCourierName);
            setPickedCourierNumber(selectedJobCourierNumber);
            persistFocus({
                courierId: selectedJobCourierId,
                mode: 'detail',
                pickedCourierName: selectedJobCourierName,
                pickedCourierNumber: selectedJobCourierNumber,
            });
        }
    });
    useEffect(() => {
        applyJobSelection();
    }, [selection]);

    const handleCourierSearchSelect = (courier: CourierSuggestion) => {
        setCourierId(courier.id);
        setPickedCourierName(courier.text);
        setPickedCourierNumber(undefined);
        setMode('detail');
        persistFocus({courierId: courier.id, pickedCourierName: courier.text, pickedCourierNumber: undefined, mode: 'detail'});
    };

    const formattedCourierLabel = formatCourierDisplayLabel(courierDisplayMode, courierName, courierNumber);
    const courierLabel = formattedCourierLabel ?? 'Selected driver';
    const [truckStatusOpen, {open: openTruckStatus, close: closeTruckStatus}] = useDisclosure(false);

    const overviewQuery = useQuery({
        queryKey: queryKeys.dispatch.driverOverview,
        queryFn: ({signal}) => fetchDriverWorkOverview({signal}),
        enabled: isUsCustomer && (mode === 'overview' || mode === 'active'),
        refetchInterval: refetchIntervalMs,
    });

    const fetchConfig = useMemo<FetchConfig>(() => ({
        fetchFn: fetchCurrentWorkJobs,
        queryKeyFn: (params: JobListSearchParams) => queryKeys.dispatch.currentWork(params),
        initialParams: {
            courierId,
            startDate,
            endDate,
            page: 0,
            pageSize: 50,
        },
        refetchInterval: refetchIntervalMs,
        // GetCurrentWorkList has no searchText/pagination support and always
        // returns the courier's full list, so the panel filters locally.
        clientSideSearch: true,
    }), [courierId, startDate, endDate, refetchIntervalMs]);

    const showDriverList = isUsCustomer && (mode === 'overview' || mode === 'active');
    // Active Drivers reuses the same overview data, narrowed to logged-in drivers.
    const driversForList = useMemo(() => {
        const all = overviewQuery.data ?? [];
        return mode === 'active'
            ? all.filter(d => d.driverStatusText === 'Active')
            : all;
    }, [overviewQuery.data, mode]);
    // The truck button acts on a focused courier — only meaningful in the detail view.
    const showTruckButton = !isUsCustomer || mode === 'detail';

    const jobList = courierId ? (
        <JobListPanel
            // Remount when the courier or date range changes so fetchConfig.initialParams re-seeds.
            key={`${courierId}-${startDate.valueOf()}-${endDate.valueOf()}`}
            showToast={showToast}
            isUsCustomer={isUsCustomer}
            appPage={AppPage.Dispatch}
            storagePrefix="dispatchCurrentWork"
            // GetCurrentWorkList deliberately returns done jobs too, so the panel has to
            // default to the courier's outstanding work (V1 mounted it the same way).
            defaultCategory="in-progress"
            hiddenCategories={CURRENT_WORK_HIDDEN_CATEGORIES}
            fetchConfig={fetchConfig}
            hideLoggedInSwitch
            undeliverableIsDone
            onJobSelect={onJobSelect}
            selectedJobId={selectedJobId}
        />
    ) : (
        <NoData
            title="No courier selected"
            message="Select a courier to view their current work."
            icon={<Icon lucide={UserSearch}/>}
        />
    );

    return (
        <Stack h="100%" gap={0} style={{minHeight: 0}}>
            <HeaderSlotPortal slot={headerSlot}>
                <Group align="center" gap={4} wrap="nowrap" style={{minWidth: 0}}>
                    {isUsCustomer && (
                        <SegmentedToggle<Mode>
                            aria-label="Current work scope"
                            value={mode}
                            onChange={(value) => {
                                setMode(value);
                                persistFocus({mode: value});
                            }}
                            data={[
                                {value: 'overview', label: 'All drivers'},
                                {value: 'active', label: 'Active drivers'},
                                {
                                    value: 'detail',
                                    disabled: !courierId,
                                    label: <span style={detailSegmentStyle}>{courierLabel}</span>,
                                },
                            ]}
                        />
                    )}
                    {showTruckButton && (
                        <HeaderActionIcon
                            label="Truck loading status"
                            disabled={!courierId}
                            onClick={openTruckStatus}
                        >
                            <Icon tabler={IconTruck} size={PANEL_CONTROL_GLYPH_SIZE}/>
                        </HeaderActionIcon>
                    )}
                    {/* US dispatchers already have the drivers overview (plus its own
                        name filter) to find a courier, so the direct lookup is only
                        needed for non-US tenants. */}
                    {!isUsCustomer && (
                        <>
                            {courierId && formattedCourierLabel && (
                                <Text fz="sm" fw={600} style={detailSegmentStyle}>{formattedCourierLabel}</Text>
                            )}
                            <Box w={200}>
                                <CourierSearchField
                                    onSelect={handleCourierSearchSelect}
                                    showToast={showToast}
                                />
                            </Box>
                        </>
                    )}
                </Group>
            </HeaderSlotPortal>
            <TruckLoadingStatusDialog
                open={truckStatusOpen}
                courierId={courierId}
                courierLabel={courierName}
                isUsCustomer={isUsCustomer}
                onClose={closeTruckStatus}
            />
            <Box style={{flex: 1, minHeight: 0, overflow: 'auto'}}>
                {showDriverList ? (
                    <CurrentWorkAllDrivers
                        drivers={driversForList}
                        loading={overviewQuery.isLoading}
                        selectedCourierId={courierId}
                        onDriverSelect={(driver: IDriverWorkOverview) => {
                            setCourierId(driver.courierId);
                            setPickedCourierName(driver.name);
                            setPickedCourierNumber(undefined);
                            setMode('detail');
                            persistFocus({courierId: driver.courierId, pickedCourierName: driver.name, pickedCourierNumber: undefined, mode: 'detail'});
                        }}
                    />
                ) : (
                    jobList
                )}
            </Box>
        </Stack>
    );
};
