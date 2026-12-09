import React from 'react';
import {fireEvent, render, screen} from '@testing-library/react';
import {MantineTestProvider} from '../../../test/utils';
import {OpenJobsList, type OpenJobsListProps} from './OpenJobsList';
import type {IOpenJobResponse} from './OpenJobsList.types';
import {createMockOpenJob} from './openJob.fixtures';

vi.mock('../../../api/session', () => ({
    getSession: () => ({timeZone: 'Pacific/Auckland', isUsCustomer: false}),
}));

const baseProps: OpenJobsListProps = {
    openJobs: [],
    isLoading: false,
    viewMode: 'table',
    sort: {column: 'reference', direction: 'asc'},
    onSort: vi.fn(),
    page: 1,
    limit: 5,
    onPageChange: vi.fn(),
    onLimitChange: vi.fn(),
};

const renderList = (props: Partial<OpenJobsListProps> = {}) =>
    render(
        <MantineTestProvider>
            <OpenJobsList {...baseProps} {...props} />
        </MantineTestProvider>,
    );

describe('OpenJobsList', () => {
    beforeEach(() => {
        localStorage.clear();
        vi.clearAllMocks();
    });

    /*
     * This is the list body only. Its chrome — card, title, collapse, view toggle —
     * belongs to whatever hosts it, because a BoxShell panel already supplies all of
     * that and would otherwise double up.
     */
    it('renders no chrome of its own', () => {
        renderList({openJobs: [createMockOpenJob()]});

        expect(screen.queryByText('Open jobs')).not.toBeInTheDocument();
        expect(screen.queryByRole('button', {name: /Collapse|Expand open jobs/})).not.toBeInTheDocument();
        expect(screen.queryByRole('radio', {name: 'Cards'})).not.toBeInTheDocument();
    });

    it('renders the empty state when there is nothing to show', () => {
        renderList();

        expect(screen.getByText('No open jobs match your current filter criteria')).toBeInTheDocument();
    });

    it('renders the table rows in table mode', () => {
        renderList({openJobs: [createMockOpenJob(), createMockOpenJob({jobId: 2, reference: 'JOB-002'})]});

        expect(screen.getByText('JOB-001')).toBeInTheDocument();
        expect(screen.getByText('JOB-002')).toBeInTheDocument();
    });

    it('groups by driver in card mode', () => {
        renderList({
            viewMode: 'cards',
            openJobs: [
                createMockOpenJob(),
                createMockOpenJob({jobId: 2, reference: 'JOB-002', driverName: 'Jane Doe'}),
            ],
        });

        expect(screen.getByText('John Smith')).toBeInTheDocument();
        expect(screen.getByText('Jane Doe')).toBeInTheDocument();
    });

    /*
     * Sort, page and page-size are the host's state: the Overview widget persists
     * them under its own keys and the Dispatch panel under different ones, so the
     * list must report and never own them.
     */
    it('reports a sort change instead of sorting itself', () => {
        const onSort = vi.fn();
        renderList({openJobs: [createMockOpenJob()], onSort});

        fireEvent.click(screen.getByRole('button', {name: /Driver/}));

        expect(onSort).toHaveBeenCalledWith({column: 'driverName', direction: 'asc'});
    });

    it('flips the direction when the active column is re-picked', () => {
        const onSort = vi.fn();
        renderList({
            openJobs: [createMockOpenJob()],
            sort: {column: 'reference', direction: 'asc'},
            onSort,
        });

        fireEvent.click(screen.getByRole('button', {name: /Job number/}));

        expect(onSort).toHaveBeenCalledWith({column: 'reference', direction: 'desc'});
    });

    it('honours the sort it is given', () => {
        renderList({
            openJobs: [
                createMockOpenJob({jobId: 1, reference: 'JOB-002'}),
                createMockOpenJob({jobId: 2, reference: 'JOB-001'}),
            ],
            sort: {column: 'reference', direction: 'asc'},
        });

        const cells = screen.getAllByRole('cell').filter(c => c.textContent?.startsWith('JOB-'));
        expect(cells.map(c => c.textContent)).toEqual(['JOB-001', 'JOB-002']);
    });

    it('sorts the pickup column by time, not by its day-first display string', () => {
        renderList({
            openJobs: [
                createMockOpenJob({jobId: 1, reference: 'JOB-FEB', pickupTime: '2024-02-01T10:00:00+13:00', _pickUpTimeStr: '01/Feb/2024 10:00'}),
                createMockOpenJob({jobId: 2, reference: 'JOB-JAN', pickupTime: '2024-01-15T10:00:00+13:00', _pickUpTimeStr: '15/Jan/2024 10:00'}),
            ],
            sort: {column: 'pickup', direction: 'asc'},
        });

        const cells = screen.getAllByRole('cell').filter(c => c.textContent?.startsWith('JOB-'));
        expect(cells.map(c => c.textContent)).toEqual(['JOB-JAN', 'JOB-FEB']);
    });

    it('counts minutes since a last completion on an earlier day from the real instant', () => {
        const twoDaysAgo = new Date(Date.now() - 2 * 24 * 60 * 60_000).toISOString();
        renderList({viewMode: 'cards', openJobs: [createMockOpenJob({lastCompleted: twoDaysAgo})]});

        expect(screen.getByText(`${2 * 24 * 60} mins ago`)).toBeInTheDocument();
    });

    it('shows only the page it is given', () => {
        renderList({
            openJobs: [
                createMockOpenJob({jobId: 1, reference: 'JOB-001'}),
                createMockOpenJob({jobId: 2, reference: 'JOB-002'}),
            ],
            limit: 1,
            page: 2,
        });

        expect(screen.queryByText('JOB-001')).not.toBeInTheDocument();
        expect(screen.getByText('JOB-002')).toBeInTheDocument();
    });

    it('shows the last page when the given page is past the end of a shrunken list', () => {
        renderList({
            openJobs: [
                createMockOpenJob({jobId: 1, reference: 'JOB-001'}),
                createMockOpenJob({jobId: 2, reference: 'JOB-002'}),
            ],
            limit: 1,
            page: 5,
        });

        expect(screen.getByText('JOB-002')).toBeInTheDocument();
        expect(screen.getByText('2–2 of 2')).toBeInTheDocument();
    });

    it('moves the stored page back to the last page once loaded, so regrown data does not jump forward', () => {
        const onPageChange = vi.fn();
        const jobs = [createMockOpenJob({jobId: 1}), createMockOpenJob({jobId: 2})];

        const {rerender} = renderList({openJobs: jobs, limit: 1, page: 5, isLoading: true, onPageChange});
        expect(onPageChange).not.toHaveBeenCalled();

        rerender(
            <MantineTestProvider>
                <OpenJobsList {...baseProps} openJobs={jobs} limit={1} page={5} isLoading={false} onPageChange={onPageChange} />
            </MantineTestProvider>,
        );
        expect(onPageChange).toHaveBeenCalledWith(2);
    });

    it('leaves the stored page alone while the list is empty', () => {
        const onPageChange = vi.fn();
        renderList({openJobs: [], limit: 1, page: 5, isLoading: false, onPageChange});
        expect(onPageChange).not.toHaveBeenCalled();
    });

    it('writes nothing to localStorage', () => {
        const setItem = vi.spyOn(Storage.prototype, 'setItem');
        renderList({openJobs: [createMockOpenJob()]});

        expect(setItem).not.toHaveBeenCalled();
        setItem.mockRestore();
    });

    it('selects a job from a table row when a handler is supplied', () => {
        const onSelectJob = vi.fn();
        renderList({openJobs: [createMockOpenJob({jobId: 42})], onSelectJob});

        fireEvent.click(screen.getByRole('button', {name: /Open job JOB-001/}));

        expect(onSelectJob).toHaveBeenCalledWith(42);
    });

    it('leaves rows inert when no select handler is supplied', () => {
        renderList({openJobs: [createMockOpenJob({jobId: 42})]});

        expect(screen.queryByRole('button', {name: /Open job JOB-001/})).not.toBeInTheDocument();
    });
});
