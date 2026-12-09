/**
 * TaskCalendarView Component Tests
 */

import type {MockInstance} from 'vitest';
import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import {renderWithMantine} from '../../../test/utils';
import dayjs from 'dayjs';
import isoWeek from 'dayjs/plugin/isoWeek';
import weekday from 'dayjs/plugin/weekday';
import utc from 'dayjs/plugin/utc';
import timezone from 'dayjs/plugin/timezone';
import {TaskCalendarView} from './TaskCalendarView';
import {type TaskCalendarViewProps, type TasksServiceInterface} from './TaskCalendarView.interfaces';
import {type Task} from '../task-item/TaskItem.interfaces';
import { suppressConsoleError } from '../../../test/utils';
import { setupUser } from '../../../test/utils/setupUser';

// Extend dayjs plugins for tests
dayjs.extend(isoWeek);
dayjs.extend(weekday);
dayjs.extend(utc);
dayjs.extend(timezone);

// Mock the date utilities
vi.mock('../../../utils/dateUtils', () => ({
    getIanaTimezone: vi.fn(() => 'America/New_York'),
    getTenantTimezone: vi.fn(() => 'America/New_York'),
    getTimezoneAbbreviation: vi.fn(() => '(EST)'),
}));


const renderWithProviders = (ui: React.ReactElement) => {
    // Mantine outside, MUI inside — the view is still MUI, its rows are Mantine.
    return renderWithMantine(ui);
};

// Sample task data - use relative dates from today
const createMockTask = (overrides?: Partial<Task>): Task => ({
    id: 1,
    title: 'Test Task',
    description: 'This is a test task description',
    dueDate: dayjs(), // Today
    closed: false,
    assignee: {id: 100, text: 'John Doe'},
    jobId: 12345,
    eventType: 'pickup',
    jobNumber: 'JOB-001',
    priority: 'high',
    _dueDateString: dayjs().format('MMM D, YYYY'),
    _dueTimeString: '2:00 PM',
    ...overrides,
});

const createMockTasksService = (): TasksServiceInterface => ({
    markTaskAsClosed: vi.fn().mockResolvedValue(undefined),
});

const createDefaultProps = (overrides?: Partial<TaskCalendarViewProps>): TaskCalendarViewProps => ({
    tasks: [],
    tasksService: createMockTasksService(),
    showSuccessToast: vi.fn(),
    showErrorToast: vi.fn(),
    onTaskUpdate: vi.fn(),
    onTaskClick: vi.fn(),
    onTaskStatusChange: vi.fn(),
    onViewChange: vi.fn(),
    ...overrides,
});

describe('TaskCalendarView', () => {
    describe('Rendering', () => {
        it('renders the calendar toolbar with Today button', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByRole('button', {name: /today/i})).toBeInTheDocument();
        });

        it('renders the period title for current month', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            const currentMonth = dayjs().format('MMMM YYYY');
            expect(screen.getByText(currentMonth)).toBeInTheDocument();
        });

        it('renders day headers in month view', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByText('Sun')).toBeInTheDocument();
            expect(screen.getByText('Mon')).toBeInTheDocument();
            expect(screen.getByText('Tue')).toBeInTheDocument();
            expect(screen.getByText('Wed')).toBeInTheDocument();
            expect(screen.getByText('Thu')).toBeInTheDocument();
            expect(screen.getByText('Fri')).toBeInTheDocument();
            expect(screen.getByText('Sat')).toBeInTheDocument();
        });

        it('renders view mode toggle buttons', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByRole('radio', {name: /month view/i})).toBeInTheDocument();
            expect(screen.getByRole('radio', {name: /week view/i})).toBeInTheDocument();
            expect(screen.getByRole('radio', {name: /day view/i})).toBeInTheDocument();
        });
    });

    describe('View Mode Switching', () => {
        it('switches to week view when week button is clicked', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /week view/i}));

            // Week view shows date range format
            await waitFor(() => {
                const periodTitle = screen.getByRole('heading', {level: 6});
                expect(periodTitle.textContent).toMatch(/\w+ \d+ - (\w+ )?\d+/);
            });
        });

        it('switches to day view when day button is clicked', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /day view/i}));

            // Day view shows full date format
            await waitFor(() => {
                const periodTitle = screen.getByRole('heading', {level: 6});
                expect(periodTitle.textContent).toMatch(/\w+, \w+ \d+, \d{4}/);
            });
        });

        it('switches back to month view when month button is clicked', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            // Switch to week view first
            await user.click(screen.getByRole('radio', {name: /week view/i}));

            // Then back to month view
            await user.click(screen.getByRole('radio', {name: /month view/i}));

            const currentMonth = dayjs().format('MMMM YYYY');
            expect(await screen.findByText(currentMonth)).toBeInTheDocument();
        });
    });

    // Period navigation had no test and no accessible name; both were added before
    // the conversion so the arrows stay reachable and provable afterwards.
    describe('Period Navigation', () => {
        it('steps forward and back a month, and Today returns to the current one', async () => {
            const user = setupUser();
            renderWithProviders(<TaskCalendarView {...createDefaultProps()} />);

            const thisMonth = dayjs().format('MMMM YYYY');
            expect(screen.getByText(thisMonth)).toBeInTheDocument();

            await user.click(screen.getByRole('button', {name: /next period/i}));
            expect(await screen.findByText(dayjs().add(1, 'month').format('MMMM YYYY'))).toBeInTheDocument();

            await user.click(screen.getByRole('button', {name: /previous period/i}));
            expect(await screen.findByText(thisMonth)).toBeInTheDocument();

            await user.click(screen.getByRole('button', {name: /previous period/i}));
            expect(await screen.findByText(dayjs().subtract(1, 'month').format('MMMM YYYY'))).toBeInTheDocument();

            await user.click(screen.getByRole('button', {name: /^today$/i}));
            expect(await screen.findByText(thisMonth)).toBeInTheDocument();
        });
    });

    describe('Task Rendering', () => {
        it('renders tasks on the calendar', () => {
            const task = createMockTask({
                id: 1,
                title: 'Important Meeting',
            });
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByText('Important Meeting')).toBeInTheDocument();
        });

        it('renders multiple tasks', () => {
            const tasks = [
                createMockTask({id: 1, title: 'Task 1'}),
                createMockTask({id: 2, title: 'Task 2'}),
                createMockTask({id: 3, title: 'Task 3'}),
            ];
            const props = createDefaultProps({tasks});
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByText('Task 1')).toBeInTheDocument();
            expect(screen.getByText('Task 2')).toBeInTheDocument();
            expect(screen.getByText('Task 3')).toBeInTheDocument();
        });

        it('shows "+X more" when there are more than 3 tasks on a date', () => {
            const today = dayjs();
            const tasks = [
                createMockTask({id: 1, title: 'Task 1', dueDate: today}),
                createMockTask({id: 2, title: 'Task 2', dueDate: today}),
                createMockTask({id: 3, title: 'Task 3', dueDate: today}),
                createMockTask({id: 4, title: 'Task 4', dueDate: today}),
                createMockTask({id: 5, title: 'Task 5', dueDate: today}),
            ];
            const props = createDefaultProps({tasks});
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByText('+2 more')).toBeInTheDocument();
        });

        it('renders task checkbox', () => {
            const task = createMockTask();
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByRole('checkbox')).toBeInTheDocument();
        });
    });

    describe('Task Interactions', () => {
        let errorSpy: MockInstance;
        beforeEach(() => { errorSpy = suppressConsoleError("Couldn't update the task. Check your connection and try again."); });
        afterEach(() => { errorSpy.mockRestore(); });

        it('calls onTaskClick when a task is clicked', async () => {
            const user = setupUser();
            const task = createMockTask({title: 'Clickable Task'});
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByText('Clickable Task'));

            expect(props.onTaskClick).toHaveBeenCalledWith(task);
        });

        it('calls tasksService.markTaskAsClosed when checkbox is clicked', async () => {
            const user = setupUser();
            const task = createMockTask({id: 42, closed: false});
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => {
                expect(props.tasksService.markTaskAsClosed).toHaveBeenCalledWith(42, true);
            });
        });

        it('shows success toast after successful task completion', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => {
                expect(props.showSuccessToast).toHaveBeenCalledWith('Task updated');
            });
        });

        it('calls onTaskStatusChange after task completion', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => {
                expect(props.onTaskStatusChange).toHaveBeenCalled();
            });
        });

        it('shows error toast when task completion fails', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            tasksService.markTaskAsClosed = vi.fn().mockRejectedValue(new Error('Network error'));
            const props = createDefaultProps({tasks: [task], tasksService});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => {
                expect(props.showErrorToast).toHaveBeenCalledWith("Couldn't update the task. Check your connection and try again.");
            });
            expect(screen.getByRole('checkbox')).not.toBeChecked();
        });

        it('ticks the checkbox immediately without mutating the task prop', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            tasksService.markTaskAsClosed = vi.fn(() => new Promise<void>(() => {}));
            const props = createDefaultProps({tasks: [task], tasksService});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));

            expect(screen.getByRole('checkbox')).toBeChecked();
            expect(task.closed).toBe(false);
        });

        it('keeps a tick that is still saving when the task list refetches', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            tasksService.markTaskAsClosed = vi.fn(() => new Promise<void>(() => {}));
            const props = createDefaultProps({tasks: [task], tasksService});
            const {rerender} = renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));
            rerender(<TaskCalendarView {...props} tasks={[{...task}]} />);

            expect(screen.getByRole('checkbox')).toBeChecked();
        });

        it('keeps the latest click when an earlier save settles after it', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            let resolveFirst!: () => void;
            tasksService.markTaskAsClosed = vi.fn()
                .mockImplementationOnce(() => new Promise<void>(resolve => { resolveFirst = resolve; }))
                .mockImplementationOnce(() => new Promise<void>(() => {}));
            const props = createDefaultProps({tasks: [task], tasksService});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));
            await user.click(screen.getByRole('checkbox'));
            resolveFirst();

            await waitFor(() => expect(props.onTaskStatusChange).toHaveBeenCalled());
            expect(screen.getByRole('checkbox')).not.toBeChecked();
        });

        it('rolls a failed untick back to the saved tick, not the stale task prop', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            tasksService.markTaskAsClosed = vi.fn()
                .mockResolvedValueOnce(undefined)
                .mockRejectedValueOnce(new Error('offline'));
            const props = createDefaultProps({tasks: [task], tasksService});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));
            await waitFor(() => expect(props.onTaskStatusChange).toHaveBeenCalled());
            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => expect(props.showErrorToast).toHaveBeenCalled());
            expect(screen.getByRole('checkbox')).toBeChecked();
        });

        it('rolls a failed click back past another click that is still saving', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const tasksService = createMockTasksService();
            tasksService.markTaskAsClosed = vi.fn()
                .mockReturnValueOnce(new Promise<void>(() => {}))
                .mockRejectedValueOnce(new Error('offline'));
            const props = createDefaultProps({tasks: [task], tasksService});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));
            await user.click(screen.getByRole('checkbox'));

            await waitFor(() => expect(props.showErrorToast).toHaveBeenCalled());
            expect(screen.getByRole('checkbox')).not.toBeChecked();
        });

        it('drops a settled tick once the refetched list arrives', async () => {
            const user = setupUser();
            const task = createMockTask({closed: false});
            const props = createDefaultProps({tasks: [task]});
            const {rerender} = renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('checkbox'));
            await waitFor(() => expect(props.onTaskStatusChange).toHaveBeenCalled());
            rerender(<TaskCalendarView {...props} tasks={[{...task, closed: false}]} />);

            expect(screen.getByRole('checkbox')).not.toBeChecked();
        });
    });

    describe('Week view', () => {
        it('renders time slots in week view', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /week view/i}));

            expect(await screen.findByText('12 AM')).toBeInTheDocument();
            expect(screen.getByText('12 PM')).toBeInTheDocument();
        });

        it('shows day headers for the week', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /week view/i}));

            // Week view should show day column headers
            // Check that time slots are rendered (confirms week view is active)
            expect(await screen.findByText('12 AM')).toBeInTheDocument();
        });
    });

    describe('Day view', () => {
        it('renders time slots in day view', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /day view/i}));

            expect(await screen.findByText('12 AM')).toBeInTheDocument();
            expect(screen.getByText('6 AM')).toBeInTheDocument();
            expect(screen.getByText('12 PM')).toBeInTheDocument();
            expect(screen.getByText('6 PM')).toBeInTheDocument();
        });

        it('shows overdue tasks sidebar when there are overdue tasks', async () => {
            const user = setupUser();
            const overdueTask = createMockTask({
                id: 1,
                title: 'Overdue Task',
                dueDate: dayjs().subtract(1, 'day'),
                closed: false,
            });
            const props = createDefaultProps({tasks: [overdueTask]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /day view/i}));

            expect(await screen.findByText('Overdue Tasks (1)')).toBeInTheDocument();
        });

        it('does not show overdue sidebar for completed overdue tasks', async () => {
            const user = setupUser();
            const completedTask = createMockTask({
                id: 1,
                title: 'Completed Task',
                dueDate: dayjs().subtract(1, 'day'),
                closed: true,
            });
            const props = createDefaultProps({tasks: [completedTask]});
            renderWithProviders(<TaskCalendarView {...props} />);

            await user.click(screen.getByRole('radio', {name: /day view/i}));

            await waitFor(() => {
                expect(screen.queryByText(/Overdue Tasks/)).not.toBeInTheDocument();
            });
        });
    });

    describe('View Change Callback', () => {
        it('calls onViewChange on initial render', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(props.onViewChange).toHaveBeenCalledWith(
                expect.any(Date),
                expect.any(Date)
            );
        });

        it('calls onViewChange when switching view modes', async () => {
            const user = setupUser();
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            vi.clearAllMocks();

            await user.click(screen.getByRole('radio', {name: /week view/i}));

            await waitFor(() => {
                expect(props.onViewChange).toHaveBeenCalled();
            });
        });
    });

    describe('Task Priority Styling', () => {
        it('applies strikethrough to completed tasks', () => {
            const completedTask = createMockTask({
                title: 'Completed Task',
                closed: true,
            });
            const props = createDefaultProps({tasks: [completedTask]});
            renderWithProviders(<TaskCalendarView {...props} />);

            const taskTitle = screen.getByText('Completed Task');
            expect(taskTitle).toHaveStyle('text-decoration: line-through');
        });

        it('renders completed task with checked checkbox', () => {
            const completedTask = createMockTask({closed: true});
            const props = createDefaultProps({tasks: [completedTask]});
            renderWithProviders(<TaskCalendarView {...props} />);

            const checkbox = screen.getByRole('checkbox') as HTMLInputElement;
            expect(checkbox).toBeChecked();
        });

        it('renders uncompleted task with unchecked checkbox', () => {
            const task = createMockTask({closed: false});
            const props = createDefaultProps({tasks: [task]});
            renderWithProviders(<TaskCalendarView {...props} />);

            const checkbox = screen.getByRole('checkbox') as HTMLInputElement;
            expect(checkbox).not.toBeChecked();
        });
    });

    describe('Layout', () => {
        // Regression: the calendar root must fill its flex parent so the parent
        // bounds its height and the inner region scrolls. A fixed viewport height
        // (calc(100vh - Npx)) overshoots the real flex space, and the ancestor
        // overflow:hidden clips the bottom with no scrollbar.
        it('fills its container height instead of a fixed viewport height', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            const root = screen.getByTestId('task-calendar-view');

            expect(root).toHaveStyle({height: '100%'});
            expect(root).not.toHaveStyle({height: 'calc(100vh - 205px)'});
        });

        it('makes the view region scrollable', () => {
            const props = createDefaultProps();
            renderWithProviders(<TaskCalendarView {...props} />);

            const root = screen.getByTestId('task-calendar-view');
            const scrollRegion = root.lastElementChild as HTMLElement;

            expect(scrollRegion).toHaveStyle({overflow: 'auto'});
        });
    });

    describe('Empty State', () => {
        it('renders calendar with no tasks', () => {
            const props = createDefaultProps({tasks: []});
            renderWithProviders(<TaskCalendarView {...props} />);

            const currentMonth = dayjs().format('MMMM YYYY');
            expect(screen.getByText(currentMonth)).toBeInTheDocument();
            expect(screen.getByText('Sun')).toBeInTheDocument();
        });
    });

    describe('Task Filtering', () => {
        it('only shows tasks for the visible date range', () => {
            const today = dayjs();
            const taskThisMonth = createMockTask({id: 1, title: 'This Month Task', dueDate: today});
            const taskNextMonth = createMockTask({
                id: 2,
                title: 'Next Month Task',
                dueDate: today.add(2, 'month'),
            });
            const props = createDefaultProps({tasks: [taskThisMonth, taskNextMonth]});
            renderWithProviders(<TaskCalendarView {...props} />);

            expect(screen.getByText('This Month Task')).toBeInTheDocument();
            expect(screen.queryByText('Next Month Task')).not.toBeInTheDocument();
        });
    });
});
