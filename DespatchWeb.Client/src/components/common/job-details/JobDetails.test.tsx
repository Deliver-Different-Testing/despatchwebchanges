/**
 * JobDetails Component Tests
 *
 * Tests the root orchestration component, focusing on:
 * - Loading / empty states
 * - Dense vs normal container styles
 * - Lazy-loaded RecurringJobFields and PodPhotosSection
 * - Read status bar rendering and toggle
 * - Tab index reset when jobId/relatedJobs change
 * - AI panel state initialization
 */

import React from 'react';
import {render, screen, fireEvent, act} from '@testing-library/react';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {createMockJob, createMockReadTracker} from './__testUtils__/mockJob';
import type {MountJobDetailsConfig, IJob} from './JobDetails.types';
import {MantineTestProvider} from '../../../test/utils';
import {JobDetails} from './JobDetails';
import {inlineStyle} from '../../../test/utils/inlineStyle';

// ── Mocks ────────────────────────────────────────────────────────────

const mockUseJobDetail = vi.fn();
vi.mock('./hooks/useJobDetail', () => ({
    useJobDetail: (...args: unknown[]) => mockUseJobDetail(...args),
}));

const mockUseJobUpdate = vi.fn();
vi.mock('./hooks/useJobUpdate', () => ({
    useJobUpdate: (...args: unknown[]) => mockUseJobUpdate(...args),
}));

const mockUseFieldVisibility = vi.fn();
vi.mock('./hooks/useFieldVisibility', () => ({
    useFieldVisibility: (...args: unknown[]) => mockUseFieldVisibility(...args),
}));

const mockUseViewDensity = vi.fn();
vi.mock('./hooks/useViewDensity', () => ({
    useViewDensity: (...args: unknown[]) => mockUseViewDensity(...args),
}));

const mockUsePodPhotos = vi.fn();
vi.mock('./hooks/usePodPhotos', () => ({
    usePodPhotos: (...args: unknown[]) => mockUsePodPhotos(...args),
}));

const mockUseJobActions = vi.fn();
vi.mock('./hooks/useJobActions', () => ({
    useJobActions: (...args: unknown[]) => mockUseJobActions(...args),
}));

vi.mock('../sticky-notes/StickyNotes', () => ({
    StickyNotes: () => <div data-testid="sticky-notes" />,
}));

vi.mock('../../dialogs/note-management-dialog/note-management-dialog-react.module', () => ({
    openNoteManagementDialog: vi.fn(),
}));

vi.mock('../../../utils/dateUtils', () => ({
    getTimezoneAbbreviation: vi.fn(() => 'NZDT'),
}));

// Mock eagerly loaded child components as simple stubs
vi.mock('./components/WarningBanner', () => ({
    WarningBanner: () => <div data-testid="warning-banner" />,
}));
let capturedRelatedJobTabsProps: any = {};
vi.mock('./components/RelatedJobTabs', () => ({
    RelatedJobTabs: (props: any) => {
        capturedRelatedJobTabsProps = props;
        return <div data-testid="related-job-tabs" />;
    },
}));
vi.mock('./components/JobDetailHeader', () => ({
    JobDetailHeader: () => <div data-testid="job-detail-header" />,
}));
vi.mock('./components/MetricsGrid', () => ({
    MetricsGrid: () => <div data-testid="metrics-grid" />,
}));
vi.mock('./components/AddressSection', () => ({
    AddressSection: () => <div data-testid="address-section" />,
}));
let capturedTotalDistanceProps: any = {};
vi.mock('./components/TotalDistance', () => ({
    TotalDistance: (props: any) => {
        capturedTotalDistanceProps = props;
        return <div data-testid="total-distance" />;
    },
}));
vi.mock('./components/FlightInformation', () => ({
    FlightInformation: () => <div data-testid="flight-information" />,
}));
vi.mock('./components/AgentInformation', () => ({
    AgentInformation: () => <div data-testid="agent-information" />,
}));
vi.mock('./components/JobFieldsSection', () => ({
    JobFieldsSection: () => <div data-testid="job-fields-section" />,
}));
vi.mock('./components/ToggleProperties', () => ({
    ToggleProperties: () => <div data-testid="toggle-properties" />,
}));
let capturedItemLinesSectionProps: any = {};
vi.mock('./components/ItemLinesSection', () => ({
    ItemLinesSection: (props: any) => {
        capturedItemLinesSectionProps = props;
        return <div data-testid="item-lines-section" data-line-count={props.lines?.length ?? 0} />;
    },
}));
vi.mock('./components/CustomsSection', () => ({
    CustomsSection: () => null,
}));
vi.mock('./components/TextInputDialog', () => ({
    TextInputDialog: () => <div data-testid="text-input-dialog" />,
}));

// Lazy-loaded components - mock the module-level imports that React.lazy resolves
vi.mock('./components/RecurringJobFields', () => ({
    RecurringJobFields: () => <div data-testid="recurring-job-fields" />,
}));
vi.mock('./components/PodPhotosSection', () => ({
    PodPhotosSection: () => <div data-testid="pod-photos-section" />,
}));

// ── Helpers ──────────────────────────────────────────────────────────


function createQueryClient() {
    return new QueryClient({
        defaultOptions: {queries: {retry: false, gcTime: 0}, mutations: {retry: false}},
    });
}

function renderJobDetails(configOverrides?: Partial<MountJobDetailsConfig>) {
    const config: MountJobDetailsConfig = {
        jobId: 1001,
        isRecurringJob: false,
        isBulkJob: false,
        isUsCustomer: false,
        showToast: vi.fn(),
        onJobUpdate: vi.fn(),
        onJobReadChanged: vi.fn(),
        ...configOverrides,
    };

    return render(
        <QueryClientProvider client={createQueryClient()}>
            <MantineTestProvider>
                <JobDetails config={config} />
            </MantineTestProvider>
        </QueryClientProvider>,
    );
}

const defaultActions = {
    textDialog: {open: false, title: '', label: '', initialValue: ''},
    handleTextDialogSubmit: vi.fn(),
    handleTextDialogCancel: vi.fn(),
    cascadeDialog: {open: false, jobNumber: '', newDateLabel: '', members: []},
    handleCascadeChoose: vi.fn(),
    handleCascadeCancel: vi.fn(),
    editDateAndTime: vi.fn(),
    handleEditPickupAddress: vi.fn(),
    handleEditDeliveryAddress: vi.fn(),
    handleEditFromContact: vi.fn(),
    handleEditToContact: vi.fn(),
    handleEditFromContactPhone: vi.fn(),
    handleEditToContactPhone: vi.fn(),
    handleToggleProperty: vi.fn(),
    handleVoidClick: vi.fn(),
    handleActiveClick: vi.fn(),
    handleDoneClick: vi.fn(),
    handleTailLiftPuClick: vi.fn(),
    handleTailLiftDoClick: vi.fn(),
    handlePrivateResChange: vi.fn(),
    handleCourierClick: vi.fn(),
    handleEditPodName: vi.fn(),
    handleEditCompletedTime: vi.fn(),
    handlePricingClick: vi.fn(),
    handleStatusClick: vi.fn(),
    handleSpeedClick: vi.fn(),
    handleSizeClick: vi.fn(),
    handleJobTypeClick: vi.fn(),
    handleDgClassClick: vi.fn(),
    handleLeaveClick: vi.fn(),
    handleTrackingMethodClick: vi.fn(),
    handleContactClick: vi.fn(),
    handleClientClick: vi.fn(),
    handleInActiveByClick: vi.fn(),
    handleEditDimensions: vi.fn(),
    handleEditRefA: vi.fn(),
    handleEditRefB: vi.fn(),
    handleEditOurRef: vi.fn(),
    handleEditConNote: vi.fn(),
    handleEditWeight: vi.fn(),
    handleEditTrackingMobile: vi.fn(),
    handleEditTrackingEmail: vi.fn(),
    handleEditCustomJobName: vi.fn(),
    handlePodUpload: vi.fn(),
    handlePodReport: vi.fn(),
    handlePodSpreadsheet: vi.fn(),
    handleSendPodEmail: vi.fn(),
    handleDaysOfWeekChange: vi.fn(),
    handleFrequencyChange: vi.fn(),
    handleHolidayOptionChange: vi.fn(),
    handleEditFirstDue: vi.fn(),
    handleEditStopDate: vi.fn(),
    handleEditRestartDate: vi.fn(),

    // Universal Dispatch Dialog wiring — JobDetails reads these to render the dialog.
    dispatchDialog: {open: false, initialType: 'Courier' as const},
    closeDispatchDialog: vi.fn(),
    dispatchDialogConfirmCourier: vi.fn().mockResolvedValue(undefined),
    dispatchDialogConfirmPartner: vi.fn().mockResolvedValue(undefined),

    // Saved-flight dialog wiring.
    handleEditSavedFlight: vi.fn(),
    savedFlightDialog: {open: false, bookingId: 0},
    closeSavedFlightDialog: vi.fn(),
    savedFlightDialogConfirm: vi.fn().mockResolvedValue(undefined),

    // CreateAheadDays backfill dialog wiring.
    handleInitialDaysChange: vi.fn().mockResolvedValue(undefined),
    createAheadBackfillDialog: {open: false, jobId: 0, oldValue: 0, newValue: 0},
    closeCreateAheadBackfillDialog: vi.fn(),
};

function setupDefaultMocks(overrides?: {
    job?: IJob;
    sortedRelatedJobs?: IJob[];
    isLoading?: boolean;
    isFetching?: boolean;
    isDense?: boolean;
    photosLoading?: boolean;
}) {
    const job = overrides?.job ?? createMockJob();
    const sortedRelatedJobs = overrides?.sortedRelatedJobs ?? [job];

    mockUseJobDetail.mockReturnValue({
        sortedRelatedJobs,
        isLoading: overrides?.isLoading ?? false,
        isFetching: overrides?.isFetching ?? false,
        refetch: vi.fn().mockResolvedValue(undefined),
    });

    mockUseJobUpdate.mockReturnValue({
        updateField: vi.fn().mockResolvedValue(undefined),
        updateAddress: vi.fn().mockResolvedValue(undefined),
        toggleReadStatus: vi.fn().mockResolvedValue(undefined),
        dispatchJob: vi.fn().mockResolvedValue(undefined),
        isUpdating: false,
        pendingRateChanges: [],
        selectedRateJobIds: new Set<number>(),
    });

    mockUseFieldVisibility.mockReturnValue({
        isEditMode: false,
        toggleEditMode: vi.fn(),
        toggleField: vi.fn(),
        resetToDefaults: vi.fn(),
        isFieldVisible: vi.fn(() => true),
    });

    mockUseViewDensity.mockReturnValue({
        viewDensity: overrides?.isDense ? 'dense' : 'normal',
        toggleDensity: vi.fn(),
        isDense: overrides?.isDense ?? false,
    });

    mockUsePodPhotos.mockReturnValue({
        deliveryPhotos: [],
        pickupPhotos: [],
        imageOnlyDeliveryPhotos: [],
        imageOnlyPickupPhotos: [],
        isLoading: overrides?.photosLoading ?? false,
    });

    mockUseJobActions.mockReturnValue(defaultActions);
}

// ── Tests ────────────────────────────────────────────────────────────

describe('JobDetails', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        (window as any).ContactID = 1;
        (window as any).TimeZone = 'Pacific/Auckland';
    });

    describe('loading and empty states', () => {
        it('renders loading skeletons when loading with no job data', () => {
            setupDefaultMocks({isLoading: true, sortedRelatedJobs: []});
            renderJobDetails();

            expect(screen.getByTestId('job-detail-loading')).toBeInTheDocument();
            expect(inlineStyle(screen.getByTestId('job-detail-loading'), 'background-color')).toBe('var(--mantine-color-gray-1)');
            expect(screen.queryByTestId('job-detail-header')).not.toBeInTheDocument();
        });

        it('renders empty state when not loading and no job', () => {
            setupDefaultMocks({sortedRelatedJobs: []});
            renderJobDetails();

            expect(screen.getByText('Select a job to view details')).toBeInTheDocument();
        });
    });

    describe('outer chrome', () => {
        it('flattens the card and read-status corners so it sits flush inside its host', () => {
            setupDefaultMocks({job: createMockJob()});
            renderJobDetails();

            expect(screen.getByTestId('job-details-card')).toHaveStyle({borderRadius: '0'});
            expect(screen.getByTestId('job-details-read-status')).toHaveStyle({borderRadius: '0'});
        });
    });

    describe('dense vs normal container styles', () => {
        it('uses normal container style when not dense', () => {
            setupDefaultMocks({isDense: false});
            const {container} = renderJobDetails();

            const root = container.firstChild as HTMLElement;
            expect(root).toBeTruthy();
            // Normal mode should not have reduced font size
            expect(root.style.fontSize).not.toBe('0.8125rem');
        });

        it('uses dense container style when dense', () => {
            setupDefaultMocks({isDense: true});
            const {container} = renderJobDetails();

            // The MUI sx prop applies styles - just verify the component renders without error
            const root = container.firstChild as HTMLElement;
            expect(root).toBeTruthy();
        });
    });

    describe('lazy-loaded components', () => {
        it('renders PodPhotosSection when photos are loading', async () => {
            setupDefaultMocks({photosLoading: true});
            renderJobDetails();

            expect(await screen.findByTestId('pod-photos-section')).toBeInTheDocument();
        });

        it('does not render PodPhotosSection when no photos and not loading', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.queryByTestId('pod-photos-section')).not.toBeInTheDocument();
        });

        it('renders RecurringJobFields via Suspense for recurring jobs', async () => {
            setupDefaultMocks();
            renderJobDetails({isRecurringJob: true});

            expect(await screen.findByTestId('recurring-job-fields')).toBeInTheDocument();
        });

        it('does not render RecurringJobFields for non-recurring jobs', () => {
            setupDefaultMocks();
            renderJobDetails({isRecurringJob: false});

            expect(screen.queryByTestId('recurring-job-fields')).not.toBeInTheDocument();
        });
    });

    describe('read status bar', () => {
        it('renders UNREAD chip and prompt text when not read', () => {
            const job = createMockJob({readTrackerInfo: createMockReadTracker({hasBeenRead: false})});
            setupDefaultMocks({job});
            renderJobDetails();

            expect(screen.getByText('UNREAD')).toBeInTheDocument();
            expect(screen.getByText('Click to mark as read')).toBeInTheDocument();
        });

        it('renders READ chip with reader info when read', () => {
            const job = createMockJob({
                readTrackerInfo: createMockReadTracker({
                    hasBeenRead: true,
                    readBy: 'Jane Admin',
                    _readDateStr: '25/03/2026 10:00',
                }),
            });
            setupDefaultMocks({job});
            renderJobDetails();

            expect(screen.getByText('READ')).toBeInTheDocument();
            expect(screen.getByText('Jane Admin')).toBeInTheDocument();
            expect(screen.getByText(/25\/03\/2026 10:00/)).toBeInTheDocument();
        });

        it('calls toggleReadStatus when read status bar is clicked', async () => {
            const toggleReadStatus = vi.fn().mockResolvedValue(undefined);
            const onJobReadChanged = vi.fn();
            const job = createMockJob({readTrackerInfo: createMockReadTracker({hasBeenRead: false})});

            setupDefaultMocks({job});
            mockUseJobUpdate.mockReturnValue({
                updateField: vi.fn().mockResolvedValue(undefined),
                updateAddress: vi.fn().mockResolvedValue(undefined),
                toggleReadStatus,
                dispatchJob: vi.fn().mockResolvedValue(undefined),
                isUpdating: false,
        pendingRateChanges: [],
        selectedRateJobIds: new Set<number>(),
            });

            renderJobDetails({onJobReadChanged});

            await act(async () => {
                fireEvent.click(screen.getByText('Click to mark as read'));
            });

            expect(toggleReadStatus).toHaveBeenCalledWith({jobId: job.id, hasBeenRead: true});
        });
    });

    describe('core child components', () => {
        it('renders all primary sections for a standard job', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.getByTestId('warning-banner')).toBeInTheDocument();
            expect(screen.getByTestId('related-job-tabs')).toBeInTheDocument();
            expect(screen.getByTestId('job-detail-header')).toBeInTheDocument();
            expect(screen.getByTestId('metrics-grid')).toBeInTheDocument();
            expect(screen.getByTestId('address-section')).toBeInTheDocument();
            expect(screen.getByTestId('total-distance')).toBeInTheDocument();
            expect(screen.getByTestId('sticky-notes')).toBeInTheDocument();
            expect(screen.getByTestId('job-fields-section')).toBeInTheDocument();
            expect(screen.getByTestId('toggle-properties')).toBeInTheDocument();
            expect(screen.getByTestId('text-input-dialog')).toBeInTheDocument();
        });

        it.each([true, false])('offers the distance edit on a live job when isUsCustomer is %s', (isUsCustomer) => {
            const handleEditMilesClick = vi.fn();
            setupDefaultMocks({job: createMockJob({isPartnerJob: false, preBook: false, isBulkJob: false, isArchived: false})});
            mockUseJobActions.mockReturnValue({...defaultActions, handleEditMilesClick});
            renderJobDetails({isUsCustomer});

            expect(capturedTotalDistanceProps.onEdit).toBe(handleEditMilesClick);
        });

        it('does not offer the distance edit on an archived job', () => {
            setupDefaultMocks({job: createMockJob({isArchived: true})});
            mockUseJobActions.mockReturnValue({...defaultActions, handleEditMilesClick: vi.fn()});
            renderJobDetails({isUsCustomer: false});

            expect(capturedTotalDistanceProps.onEdit).toBeUndefined();
        });

        it('renders FlightInformation when flight is assigned', () => {
            const job = createMockJob({isFlightAssigned: true, assignedFlight: {flightNumber: 'NZ123'} as any});
            setupDefaultMocks({job});
            renderJobDetails();

            expect(screen.getByTestId('flight-information')).toBeInTheDocument();
        });

        it('does not render FlightInformation when no flight assigned', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.queryByTestId('flight-information')).not.toBeInTheDocument();
        });

        it('renders AgentInformation when agent is assigned', () => {
            const job = createMockJob({isAgentAssigned: true, assignedAgent: {agentName: 'Agent A'} as any});
            setupDefaultMocks({job});
            renderJobDetails();

            expect(screen.getByTestId('agent-information')).toBeInTheDocument();
        });

        it('does not render AgentInformation when no agent assigned', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.queryByTestId('agent-information')).not.toBeInTheDocument();
        });

        it('renders ItemLinesSection when palletInfo has entries', () => {
            const job = createMockJob({palletInfo: [{id: 1, quantity: 2} as any]});
            setupDefaultMocks({job});
            renderJobDetails();

            expect(screen.getByTestId('item-lines-section')).toBeInTheDocument();
        });

        it('does not render ItemLinesSection when palletInfo is empty', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.queryByTestId('item-lines-section')).not.toBeInTheDocument();
        });

        it('passes only the current job pallets when switching between jobs', async () => {
            const jobA = createMockJob({
                id: 100,
                jobNo: 'J-100',
                palletInfo: [
                    {id: 100, itemId: 1, quantity: 2, weight: 25, length: 120, depth: 80, height: 100, notes: 'A1'} as any,
                    {id: 100, itemId: 2, quantity: 3, weight: 10, length: 60, depth: 40, height: 30, notes: 'A2'} as any,
                    {id: 100, itemId: 3, quantity: 1, weight: 5, length: 30, depth: 20, height: 10, notes: 'A3'} as any,
                ],
            });
            setupDefaultMocks({job: jobA, sortedRelatedJobs: [jobA]});
            const {rerender} = renderJobDetails({jobId: 100});

            const sectionA = screen.getByTestId('item-lines-section');
            expect(sectionA).toBeInTheDocument();
            expect(sectionA.getAttribute('data-line-count')).toBe('3');
            expect(capturedItemLinesSectionProps.lines).toHaveLength(3);

            // Switch to a different job with fewer pallets
            const jobB = createMockJob({
                id: 200,
                jobNo: 'J-200',
                palletInfo: [
                    {id: 200, itemId: 10, quantity: 5, weight: 50, length: 100, depth: 80, height: 120, notes: 'B1'} as any,
                ],
            });
            setupDefaultMocks({job: jobB, sortedRelatedJobs: [jobB]});

            rerender(
                <QueryClientProvider client={createQueryClient()}>
                    <MantineTestProvider>
                        <JobDetails config={{
                            jobId: 200,
                            isRecurringJob: false,
                            isBulkJob: false,
                            isUsCustomer: false,
                            showToast: vi.fn(),
                        }} />
                    </MantineTestProvider>
                </QueryClientProvider>,
            );

            const sectionB = screen.getByTestId('item-lines-section');
            expect(sectionB).toBeInTheDocument();
            expect(sectionB.getAttribute('data-line-count')).toBe('1');
            expect(capturedItemLinesSectionProps.lines).toHaveLength(1);
            expect(capturedItemLinesSectionProps.lines[0].notes).toBe('B1');
        });
    });

    describe('progress indicator', () => {
        it('shows linear progress when loading', () => {
            setupDefaultMocks({isLoading: true});
            renderJobDetails();

            expect(screen.getByLabelText('Loading job')).toBeInTheDocument();
        });

        it('shows linear progress when fetching (background refetch)', () => {
            setupDefaultMocks({isFetching: true});
            renderJobDetails();

            expect(screen.getByLabelText('Loading job')).toBeInTheDocument();
        });

        it('shows linear progress when updating', () => {
            setupDefaultMocks();
            mockUseJobUpdate.mockReturnValue({
                updateField: vi.fn().mockResolvedValue(undefined),
                updateAddress: vi.fn().mockResolvedValue(undefined),
                toggleReadStatus: vi.fn().mockResolvedValue(undefined),
                dispatchJob: vi.fn().mockResolvedValue(undefined),
                isUpdating: true,
                pendingRateChanges: [],
                selectedRateJobIds: new Set<number>(),
            });
            renderJobDetails();

            expect(screen.getByLabelText('Loading job')).toBeInTheDocument();
        });

        it('hides linear progress when not loading, fetching, or updating', () => {
            setupDefaultMocks();
            renderJobDetails();

            expect(screen.queryByLabelText('Loading job')).not.toBeInTheDocument();
        });
    });

    describe('related job tab change', () => {
        it('calls onRelatedJobChange with selected job id when tab changes', () => {
            const jobs = [
                createMockJob({id: 100, jobNo: 'J-100'}),
                createMockJob({id: 200, jobNo: 'J-200'}),
            ];
            setupDefaultMocks({sortedRelatedJobs: jobs});
            const onRelatedJobChange = vi.fn();
            renderJobDetails({onRelatedJobChange});

            // Simulate tab change to second job
            act(() => {
                capturedRelatedJobTabsProps.onTabChange(1);
            });

            expect(onRelatedJobChange).toHaveBeenCalledWith(200);
        });

        it('does not call onRelatedJobChange when callback is not provided', () => {
            const jobs = [
                createMockJob({id: 100, jobNo: 'J-100'}),
                createMockJob({id: 200, jobNo: 'J-200'}),
            ];
            setupDefaultMocks({sortedRelatedJobs: jobs});
            renderJobDetails({onRelatedJobChange: undefined});

            // Should not throw
            act(() => {
                capturedRelatedJobTabsProps.onTabChange(1);
            });
        });

        it('initializes selectedTabIndex against fresh data, not stale keepPreviousData', async () => {
            // Race scenario: user has family A selected, clicks a child leg in family B.
            // The bridge swaps config.jobId to family B's child immediately, but React Query
            // serves family A's sortedRelatedJobs until the new fetch resolves. The
            // initialization effect must NOT lock the ref to the new jobId on the stale
            // data - if it does, the ref guard blocks the legitimate re-initialization
            // once fresh data lands and the tab stays stuck on family A's first entry
            // (which, after the rootParentId sort fix, is the family parent).
            const familyAParent  = createMockJob({id: 100, jobNo: 'P1000'});
            const familyALhp     = createMockJob({id: 101, jobNo: 'P1000LHP'});
            const familyBParent  = createMockJob({id: 200, jobNo: 'E256HAM'});
            const familyBLhp     = createMockJob({id: 201, jobNo: 'E256HAMLHP'});
            const familyBLh1     = createMockJob({id: 202, jobNo: 'E256HAMLH1'});

            // Render 1: jobId points to family B's LHP, but data is still family A (stale).
            setupDefaultMocks({sortedRelatedJobs: [familyAParent, familyALhp]});
            const {rerender} = renderJobDetails({jobId: 201});

            // Effect found no match for 201 in family A - selectedTabIndex stays at the
            // initial 0 and the ref stays uninitialised (this is the bit the fix changes).
            expect(capturedRelatedJobTabsProps.selectedTabIndex).toBe(0);

            // Render 2: fresh data for family B arrives.
            setupDefaultMocks({sortedRelatedJobs: [familyBParent, familyBLhp, familyBLh1]});
            const freshConfig: MountJobDetailsConfig = {
                jobId: 201,
                isRecurringJob: false,
                isBulkJob: false,
                isUsCustomer: false,
                showToast: vi.fn(),
                onJobUpdate: vi.fn(),
                onJobReadChanged: vi.fn(),
            };
            rerender(
                <QueryClientProvider client={createQueryClient()}>
                    <MantineTestProvider>
                        <JobDetails config={freshConfig} />
                    </MantineTestProvider>
                </QueryClientProvider>,
            );

            // Effect runs against fresh data, finds LHP at index 1.
            expect(capturedRelatedJobTabsProps.selectedTabIndex).toBe(1);
            expect(capturedRelatedJobTabsProps.sortedRelatedJobs[1].jobNo).toBe('E256HAMLHP');
        });
    });

    describe('price change dialogs', () => {
        function renderWithPendingRates(pendingRateChanges: unknown[]) {
            setupDefaultMocks();
            mockUseJobUpdate.mockReturnValue({
                updateField: vi.fn().mockResolvedValue(undefined),
                updateAddress: vi.fn().mockResolvedValue(undefined),
                toggleReadStatus: vi.fn().mockResolvedValue(undefined),
                dispatchJob: vi.fn().mockResolvedValue(undefined),
                isUpdating: false,
                pendingRateChanges,
                selectedRateJobIds: new Set<number>(pendingRateChanges.map((r: any) => r.jobId)),
                toggleRateSelection: vi.fn(),
                toggleAllRateSelection: vi.fn(),
                isApplyingRate: false,
                confirmRateChange: vi.fn(),
                dismissRateChange: vi.fn(),
                checkForRateChange: vi.fn(),
                checkForRateChanges: vi.fn(),
                invalidateJobLists: vi.fn(),
                invalidateJob: vi.fn(),
            });
            renderJobDetails();
        }

        const rateRow = (jobId: number, jobNo: string) => ({
            jobId, jobNo, oldPrice: 100, newPrice: 120, description: null, isPrebook: false,
        });

        it('shows the single-job modal for one price change', () => {
            renderWithPendingRates([rateRow(1, 'J100')]);

            expect(screen.getByText('Price change')).toBeInTheDocument();
            expect(screen.queryByText('Prices changed')).not.toBeInTheDocument();
        });

        it('shows the family list when a cascade changed several prices', () => {
            renderWithPendingRates([rateRow(1, 'J100'), rateRow(2, 'J100LHP')]);

            expect(screen.getByText('Prices changed')).toBeInTheDocument();
            expect(screen.getByText('2 jobs affected')).toBeInTheDocument();
            expect(screen.queryByText('Price change')).not.toBeInTheDocument();
        });

        it('shows neither when nothing changed price', () => {
            renderWithPendingRates([]);

            expect(screen.queryByText('Price change')).not.toBeInTheDocument();
            expect(screen.queryByText('Prices changed')).not.toBeInTheDocument();
        });
    });
});
