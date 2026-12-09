/**
 * SearchCriteriaPanel Component Tests
 *
 * Optimised: tests sharing identical setup consolidated into single renders.
 */

import type {Mock} from 'vitest';
import React from 'react';
import {screen, act, waitFor} from '@testing-library/react';
import {type UserEvent} from '@testing-library/user-event';
import dayjs from 'dayjs';
import {SearchCriteriaPanel, type SearchCriteriaPanelProps} from './SearchCriteriaPanel';
import { renderWithMantine as renderWithTheme } from '../../../test/utils';
import { setupUser } from '../../../test/utils/setupUser';

// Shared fast userEvent instance (see setupUser).
const userEvent = setupUser();

// The dates the stub picker reports when its buttons are clicked.
const mockPickedFrom = dayjs('2026-08-12');
const mockPickedTo = dayjs('2026-08-20');

// Mock DateRangePicker to avoid LocalizationProvider/DatePicker complexity.
// The stub still drives the panel's local date state, so tests can verify the
// panel hands the dates the user just picked to whichever action they trigger.
vi.mock('../date-range-picker/DateRangePicker', () => ({
    DateRangePicker: ({onFromDateChange, onToDateChange}: {
        onFromDateChange: (d: unknown) => void;
        onToDateChange: (d: unknown) => void;
    }) => (
        <div data-testid="date-range-picker">
            <button type="button" onClick={() => onFromDateChange(mockPickedFrom)}>pick-from</button>
            <button type="button" onClick={() => onToDateChange(mockPickedTo)}>pick-to</button>
        </div>
    ),
}));

function createDefaultProps(overrides?: Partial<SearchCriteriaPanelProps>): SearchCriteriaPanelProps {
    return {
        dateSearchRange: 'today',
        fromDate: dayjs('2024-01-01'),
        toDate: dayjs('2024-01-31'),
        onSearchRangeChange: vi.fn(),
        onFromDateChange: vi.fn(),
        onToDateChange: vi.fn(),
        onCriteriaChange: vi.fn(),
        onSearch: vi.fn(),
        onDownload: vi.fn(),
        onClientReport: vi.fn(),
        onPriceDetailReport: vi.fn(),
        onDailyChargeReport: vi.fn(),
        onUpload: vi.fn(),
        onClientSearch: vi.fn().mockResolvedValue([]),
        onCourierSearch: vi.fn().mockResolvedValue([]),
        onSpeedSearch: vi.fn().mockResolvedValue([]),
        ...overrides,
    };
}

describe('SearchCriteriaPanel', () => {
    let user: UserEvent;

    beforeEach(() => {
        vi.useFakeTimers({shouldAdvanceTime: true});
        user = setupUser({advanceTimers: vi.advanceTimersByTime});
    });

    afterEach(() => {
        vi.useRealTimers();
    });

    // The button carries an explicit aria-label, so it keeps its accessible name
    // even while disabled inside the tooltip's <span> wrapper.
    const getClientReportButton = () =>
        screen.getByRole('button', {name: 'Client report'});

    // ── Rendering: all labels, inputs, buttons, DateRangePicker (single render) ─
    it('renders all section labels, inputs, buttons, and DateRangePicker', () => {
        renderWithTheme(<SearchCriteriaPanel {...createDefaultProps()} />);

        // Section labels (visible without expanding Advanced)
        expect(screen.getByText('Date range')).toBeInTheDocument();
        expect(screen.getByText('Clients')).toBeInTheDocument();
        expect(screen.getByText('Couriers')).toBeInTheDocument();
        expect(screen.getByText('Speeds')).toBeInTheDocument();
        expect(screen.getByText('Job number')).toBeInTheDocument();
        expect(screen.getByText('General search')).toBeInTheDocument();

        // Advanced toggle button present
        expect(screen.getByRole('button', {name: /Advanced/})).toBeInTheDocument();

        // DateRangePicker
        expect(screen.getByTestId('date-range-picker')).toBeInTheDocument();

        // Text inputs (visible without expanding)
        expect(screen.getByPlaceholderText('Enter job number')).toBeInTheDocument();
        expect(screen.getByPlaceholderText('Address, name, reference…')).toBeInTheDocument();

        // Advanced fields hidden by default
        expect(screen.queryByPlaceholderText('Enter job ID')).not.toBeVisible();
        expect(screen.queryByPlaceholderText('Enter bulk job ID')).not.toBeVisible();

        // Action buttons
        expect(screen.getByRole('button', {name: 'Search'})).toBeInTheDocument();
        expect(screen.getByRole('button', {name: 'Download'})).toBeInTheDocument();
        expect(getClientReportButton()).toBeInTheDocument();
        expect(screen.getByRole('button', {name: 'Upload prices'})).toBeInTheDocument();

        // Client report disabled when no clients selected
        expect(getClientReportButton()).toBeDisabled();
    });

    // ── Network partner session: hide the two report exports, keep Download ─
    it('hides Client report and Price detail report for a network partner session, keeps Download', () => {
        (window as any).IsNetworkPartner = true;
        try {
            renderWithTheme(<SearchCriteriaPanel {...createDefaultProps()} />);

            expect(screen.getByRole('button', {name: 'Download'})).toBeInTheDocument();
            expect(screen.queryByRole('button', {name: 'Client report'})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: 'Price detail report'})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: 'Daily charge report'})).not.toBeInTheDocument();
        } finally {
            (window as any).IsNetworkPartner = undefined;
        }
    });

    // ── Text Input Handlers: type and clear all fields (single render) ─
    it('calls onCriteriaChange for all text inputs on type and clear', async () => {
        const props = createDefaultProps();
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        // Expand Advanced section to access Job ID and Bulk job ID
        await user.click(screen.getByRole('button', {name: /Advanced/}));

        // Job ID
        const jobIdInput = screen.getByPlaceholderText('Enter job ID');
        await user.click(jobIdInput);
        await user.paste('123');
        expect(props.onCriteriaChange).toHaveBeenCalledWith('jobId', 123);
        (props.onCriteriaChange as Mock).mockClear();
        await user.clear(jobIdInput);
        expect(props.onCriteriaChange).toHaveBeenCalledWith('jobId', undefined);

        // Bulk job ID
        (props.onCriteriaChange as Mock).mockClear();
        const bulkJobIdInput = screen.getByPlaceholderText('Enter bulk job ID');
        await user.click(bulkJobIdInput);
        await user.paste('456');
        expect(props.onCriteriaChange).toHaveBeenCalledWith('bulkJobId', 456);
        (props.onCriteriaChange as Mock).mockClear();
        await user.clear(bulkJobIdInput);
        expect(props.onCriteriaChange).toHaveBeenCalledWith('bulkJobId', undefined);

        // Job number
        (props.onCriteriaChange as Mock).mockClear();
        const jobNoInput = screen.getByPlaceholderText('Enter job number');
        await user.click(jobNoInput);
        await user.paste('JOB-001');
        expect(props.onCriteriaChange).toHaveBeenLastCalledWith('job', 'JOB-001');
        (props.onCriteriaChange as Mock).mockClear();
        await user.clear(jobNoInput);
        expect(props.onCriteriaChange).toHaveBeenCalledWith('job', undefined);

        // General search
        (props.onCriteriaChange as Mock).mockClear();
        const wildInput = screen.getByPlaceholderText('Address, name, reference…');
        await user.click(wildInput);
        await user.paste('test query');
        expect(props.onCriteriaChange).toHaveBeenLastCalledWith('wild', 'test query');
        (props.onCriteriaChange as Mock).mockClear();
        await user.clear(wildInput);
        expect(props.onCriteriaChange).toHaveBeenCalledWith('wild', undefined);
    });

    // ── Enter Key triggers search in all fields (single render) ───
    it('Enter key triggers onSearch in all text inputs', async () => {
        const props = createDefaultProps();
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        // Expand Advanced to access Job ID and Bulk job ID
        await user.click(screen.getByRole('button', {name: /Advanced/}));

        // Job ID
        await user.click(screen.getByPlaceholderText('Enter job ID'));
        await user.keyboard('{Enter}');
        expect(props.onSearch).toHaveBeenCalledTimes(1);

        // Bulk job ID
        await user.click(screen.getByPlaceholderText('Enter bulk job ID'));
        await user.keyboard('{Enter}');
        expect(props.onSearch).toHaveBeenCalledTimes(2);

        // Job number
        await user.click(screen.getByPlaceholderText('Enter job number'));
        await user.keyboard('{Enter}');
        expect(props.onSearch).toHaveBeenCalledTimes(3);

        // General search
        await user.click(screen.getByPlaceholderText('Address, name, reference…'));
        await user.keyboard('{Enter}');
        expect(props.onSearch).toHaveBeenCalledTimes(4);
    });

    // ── Action Buttons: Search, Download, Upload (single render) ────
    it('calls correct handlers for Search, Download, and Upload buttons', async () => {
        const props = createDefaultProps();
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        await user.click(screen.getByRole('button', {name: 'Search'}));
        // Search flushes local dates to AngularJS before triggering search
        expect(props.onFromDateChange).toHaveBeenCalledTimes(1);
        expect(props.onToDateChange).toHaveBeenCalledTimes(1);
        expect(props.onSearch).toHaveBeenCalledTimes(1);

        await user.click(screen.getByRole('button', {name: 'Download'}));
        expect(props.onDownload).toHaveBeenCalledTimes(1);

        await user.click(screen.getByRole('button', {name: 'Price detail report'}));
        expect(props.onPriceDetailReport).toHaveBeenCalledTimes(1);

        await user.click(screen.getByRole('button', {name: 'Upload prices'}));
        expect(props.onUpload).toHaveBeenCalledTimes(1);
    });

    it('offers the Daily charge report as customer or internal copy in Excel or PDF', async () => {
        const props = createDefaultProps();
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        await user.click(screen.getByRole('button', {name: 'Daily charge report'}));
        await user.click(await screen.findByRole('menuitem', {name: 'Internal copy, PDF'}));
        expect(props.onDailyChargeReport).toHaveBeenCalledWith({copy: 'Internal', format: 'pdf'}, expect.anything());

        await user.click(screen.getByRole('button', {name: 'Daily charge report'}));
        await user.click(await screen.findByRole('menuitem', {name: 'Customer copy, Excel'}));
        expect(props.onDailyChargeReport).toHaveBeenLastCalledWith({copy: 'Customer', format: 'xlsx'}, expect.anything());
    });

    // ── Dates are handed to the action, not left for the parent to read back ──
    // The parent commits them with setState, which has not landed by the time the
    // action runs — so the panel must pass them through or the first search uses
    // the previous range.
    it('passes the dates just picked to every date-driven action', async () => {
        const props = createDefaultProps({
            onClientSearch: vi.fn().mockResolvedValue([{id: 1, text: 'Acme Corp'}]),
        });
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        await user.click(screen.getByRole('button', {name: 'pick-from'}));
        await user.click(screen.getByRole('button', {name: 'pick-to'}));

        const pickedDates = {fromDate: mockPickedFrom, toDate: mockPickedTo};

        await user.click(screen.getByRole('button', {name: 'Search'}));
        expect(props.onSearch).toHaveBeenCalledWith(pickedDates);

        await user.click(screen.getByRole('button', {name: 'Download'}));
        expect(props.onDownload).toHaveBeenCalledWith(pickedDates);

        await user.click(screen.getByRole('button', {name: 'Price detail report'}));
        expect(props.onPriceDetailReport).toHaveBeenCalledWith(pickedDates);

        // Client report needs a selected client before it is enabled.
        await user.type(screen.getByPlaceholderText('Search clients…'), 'ac');
        await act(async () => {
            vi.advanceTimersByTime(300);
        });
        await user.click(await screen.findByRole('option', {name: 'Acme Corp'}));
        await user.click(getClientReportButton());
        expect(props.onClientReport).toHaveBeenCalledWith(pickedDates);

        // Every action also commits the dates upward so the parent stays in sync.
        expect(props.onFromDateChange).toHaveBeenCalledWith(mockPickedFrom);
        expect(props.onToDateChange).toHaveBeenCalledWith(mockPickedTo);
    });

    // ── Client report: enabled when client selected, calls handler (single render) ─
    it('enables Client report when client selected and calls onClientReport', async () => {
        const props = createDefaultProps({
            onClientSearch: vi.fn().mockResolvedValue([{id: 1, text: 'Acme Corp'}]),
        });
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        // Select a client
        const clientsInput = screen.getByPlaceholderText('Search clients…');
        await user.type(clientsInput, 'ac');
        await act(async () => {
            vi.advanceTimersByTime(300);
        });

        const option = await screen.findByRole('option', {name: 'Acme Corp'});
        await user.click(option);

        // Client report enabled and clickable
        expect(getClientReportButton()).toBeEnabled();
        await user.click(getClientReportButton());
        expect(props.onClientReport).toHaveBeenCalledTimes(1);
    });

    // ── ChipsAutocomplete: search triggers and chip selection (single render) ─
    it('triggers search callbacks on autocomplete input and selects chips', async () => {
        const props = createDefaultProps({
            onClientSearch: vi.fn().mockResolvedValue([
                {id: 1, text: 'Acme Corp'},
                {id: 2, text: 'Beta Inc'},
            ]),
        });
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        // Clients search + select
        await user.type(screen.getByPlaceholderText('Search clients…'), 'ac');
        await act(async () => {
            vi.advanceTimersByTime(300);
        });
        expect(props.onClientSearch).toHaveBeenCalledWith('ac');

        const option = await screen.findByRole('option', {name: 'Acme Corp'});
        await user.click(option);
        expect(props.onCriteriaChange).toHaveBeenCalledWith('clients', [{id: 1, text: 'Acme Corp'}]);

        // Couriers search
        await user.type(screen.getByPlaceholderText('Search couriers…'), 'j');
        await act(async () => {
            vi.advanceTimersByTime(300);
        });
        expect(props.onCourierSearch).toHaveBeenCalledWith('j');

        // Speeds search
        await user.type(screen.getByPlaceholderText('Search speeds…'), 's');
        await act(async () => {
            vi.advanceTimersByTime(300);
        });
        expect(props.onSpeedSearch).toHaveBeenCalledWith('s');
    });

    // ── Advanced section: collapsed by default, toggles open/closed ─
    it('shows Job ID and Bulk job ID fields when Advanced is expanded', async () => {
        renderWithTheme(<SearchCriteriaPanel {...createDefaultProps()} />);

        // Collapsed by default — fields not visible
        expect(screen.queryByPlaceholderText('Enter job ID')).not.toBeVisible();
        expect(screen.queryByPlaceholderText('Enter bulk job ID')).not.toBeVisible();

        // Click Advanced to expand
        await user.click(screen.getByRole('button', {name: /Advanced/}));

        // Fields now visible. Mantine's Collapse settles its height one tick after
        // the state change, so this waits rather than asserting synchronously.
        await waitFor(() => {
            expect(screen.getByPlaceholderText('Enter job ID')).toBeVisible();
        });
        expect(screen.getByPlaceholderText('Enter bulk job ID')).toBeVisible();
        expect(screen.getByText('Job ID')).toBeVisible();
        expect(screen.getByText('Bulk job ID')).toBeVisible();
    });

    // ── Mutual exclusivity: Job ID and Bulk job ID disable each other ─
    it('disables Bulk job ID when Job ID has a value and vice versa', async () => {
        const props = createDefaultProps();
        renderWithTheme(<SearchCriteriaPanel {...props} />);

        // Expand Advanced
        await user.click(screen.getByRole('button', {name: /Advanced/}));

        const jobIdInput = screen.getByPlaceholderText('Enter job ID') as HTMLInputElement;
        const bulkJobIdInput = screen.getByPlaceholderText('Enter bulk job ID') as HTMLInputElement;

        // Both enabled initially
        expect(jobIdInput).toBeEnabled();
        expect(bulkJobIdInput).toBeEnabled();

        // Type in Job ID — Bulk job ID becomes disabled
        await user.click(jobIdInput);
        await user.paste('5');
        expect(bulkJobIdInput).toBeDisabled();
        expect(jobIdInput).toBeEnabled();

        // Clear Job ID — both enabled again
        await user.clear(jobIdInput);
        expect(bulkJobIdInput).toBeEnabled();

        // Type in Bulk job ID — Job ID becomes disabled
        await user.click(bulkJobIdInput);
        await user.paste('99');
        expect(jobIdInput).toBeDisabled();
        expect(bulkJobIdInput).toBeEnabled();
    });
});
