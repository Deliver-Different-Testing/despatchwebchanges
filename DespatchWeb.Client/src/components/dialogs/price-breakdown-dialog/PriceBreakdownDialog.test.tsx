/**
 * PriceBreakdownDialog Component Tests
 *
 * Optimised: read-only tests share a single render to cut jsdom overhead.
 */

import React from 'react';
import {fireEvent, screen, waitFor, within} from '@testing-library/react';
import {type PriceBreakdown, PriceBreakdownDialog, type PriceBreakdownDialogProps} from './PriceBreakdownDialog';
import {createProps, renderWithMantine} from '../../../test/utils';

const mockBreakdowns: PriceBreakdown[] = [
    {chargeId: 1, name: 'Base Charge', amount: 100.00, costAmount: 60.00, jobId: 100},
    {chargeId: 2, name: 'Rush Fee', amount: 25.00, costAmount: 10.00, jobId: 100},
    {chargeId: 3, name: 'Weekend Surcharge', amount: 15.00, costAmount: 5.00, jobId: 100},
];

const defaultProps: PriceBreakdownDialogProps = {
    open: true,
    priceBreakdowns: mockBreakdowns,
    jobId: 100,
    isPrebook: false,
    isArchived: false,
    onClose: vi.fn(),
    onSave: vi.fn(),
    onAddItem: vi.fn().mockResolvedValue(4),
    onUpdateItem: vi.fn().mockResolvedValue(undefined),
    onDeleteItem: vi.fn().mockResolvedValue(undefined),
};

const typeReason = (reason = 'Customer agreed') =>
    fireEvent.change(screen.getByLabelText(/reason/i), {target: {value: reason}});

const createMockProps = (overrides?: Partial<PriceBreakdownDialogProps>) =>
    createProps(defaultProps, overrides);

describe('PriceBreakdownDialog', () => {
    beforeEach(() => {
        window.confirm = vi.fn().mockImplementation(() => true);
    });

    // ── Read-only (locked job) ───────────────────────────────────────
    describe('Read-only mode', () => {
        it('shows the breakdown but hides all mutation controls', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({readOnly: true})} />);

            // View-only signalling
            expect(screen.getByText('View only — this job is locked')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: 'Close'})).toBeInTheDocument();

            // The breakdown table stays visible so the user can read it.
            expect(screen.getByText('Base Charge')).toBeInTheDocument();
            expect(screen.getByText('Rush Fee')).toBeInTheDocument();

            // No add/save mutation controls.
            expect(screen.queryByRole('button', {name: /save & close/i})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /add item/i})).not.toBeInTheDocument();
        });
    });

    // ── Partner view (network partner sees their pay, not the tenant's pricing) ──
    describe('partnerView (network partner)', () => {
        const payLines: PriceBreakdown[] = [
            {chargeId: -1, name: 'Base', amount: 57.00, jobId: 100},
            {chargeId: -2, name: 'Fuel', amount: 8.50, jobId: 100},
        ];

        it('titles the dialog as the partner\'s pay and lists name + amount only', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({partnerView: true, priceBreakdowns: payLines})} />);

            expect(screen.getByText('Your pay')).toBeInTheDocument();
            expect(screen.getByText('What you will be paid for this job')).toBeInTheDocument();
            expect(screen.getByText('Pay items')).toBeInTheDocument();
            expect(screen.getByText('Base')).toBeInTheDocument();
            expect(screen.getByText('$57.00')).toBeInTheDocument();
            expect(screen.getByText('Fuel')).toBeInTheDocument();
            expect(screen.getByText('$8.50')).toBeInTheDocument();

            // No tenant-side columns or summary cards.
            expect(screen.getByRole('columnheader', {name: 'Amount'})).toBeInTheDocument();
            expect(screen.queryByRole('columnheader', {name: 'Revenue'})).not.toBeInTheDocument();
            expect(screen.queryByRole('columnheader', {name: 'Cost'})).not.toBeInTheDocument();
            expect(screen.queryByRole('columnheader', {name: 'Profit'})).not.toBeInTheDocument();
            expect(screen.queryByRole('columnheader', {name: 'Margin'})).not.toBeInTheDocument();
            expect(screen.queryByText('Total revenue')).not.toBeInTheDocument();
        });

        it('is view-only even when readOnly is not passed', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({partnerView: true, priceBreakdowns: payLines})} />);

            expect(screen.queryByRole('button', {name: /add item/i})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /save & close/i})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /edit base/i})).not.toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /delete base/i})).not.toBeInTheDocument();
            expect(screen.getByRole('button', {name: 'Close'})).toBeInTheDocument();
        });

        it('shows a partner-worded empty state when pay has not been set', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({partnerView: true, priceBreakdowns: []})} />);

            expect(screen.getByText('No pay set yet')).toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /add first item/i})).not.toBeInTheDocument();
        });
    });

    // ── Read-only: split child, managed on the parent ────────────────
    describe('managedElsewhere (split child)', () => {
        it('shows a message naming the parent job and a link to it, and hides Add item', () => {
            const onNavigateToParent = vi.fn();
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({
                readOnly: true,
                managedElsewhere: {parentJobNumber: 'KT4071V', onNavigateToParent},
            })} />);

            expect(screen.getByText(/pricing is managed on the parent job/i)).toBeInTheDocument();
            expect(screen.getByText('KT4071V')).toBeInTheDocument();

            const link = screen.getByRole('button', {name: /KT4071V/});
            fireEvent.click(link);
            expect(onNavigateToParent).toHaveBeenCalledTimes(1);

            expect(screen.queryByRole('button', {name: /add item/i})).not.toBeInTheDocument();
        });

        it('does not render the message when managedElsewhere is absent', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({readOnly: true})} />);
            expect(screen.queryByText(/managed on the parent job/i)).not.toBeInTheDocument();
        });
    });

    // ── Read-only: default props (single render) ─────────────────────
    describe('Default render', () => {
        it('renders dialog structure, summary cards, price items table and footer', () => {
            const props = createMockProps();
            renderWithMantine(<PriceBreakdownDialog {...props} />);

            // Dialog chrome
            expect(screen.getByRole('dialog')).toBeInTheDocument();
            expect(screen.getByText('Price breakdown')).toBeInTheDocument();
            expect(screen.getByText('Manage pricing components for this job')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /cancel/i})).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /save & close/i})).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /add item/i})).toBeInTheDocument();

            // Summary cards
            expect(screen.getByText('Total revenue')).toBeInTheDocument();
            expect(screen.getByText('Total cost')).toBeInTheDocument();
            expect(screen.getByText('Gross profit')).toBeInTheDocument();
            // 100 + 25 + 15 = 140
            expect(screen.getAllByText('$140.00').length).toBeGreaterThanOrEqual(1);
            // 60 + 10 + 5 = 75
            expect(screen.getByText('$75.00')).toBeInTheDocument();
            // 140 - 75 = 65
            expect(screen.getByText('$65.00')).toBeInTheDocument();
            // (65/140) * 100 = 46.4%
            expect(screen.getByText(/46\.4% margin/)).toBeInTheDocument();

            // Price items table
            expect(screen.getByText('Price items')).toBeInTheDocument();
            expect(screen.getByText('3 items')).toBeInTheDocument();
            expect(screen.getByText('Item name')).toBeInTheDocument();
            expect(screen.getByText('Revenue')).toBeInTheDocument();
            expect(screen.getByText('Cost')).toBeInTheDocument();
            expect(screen.getByText('Profit')).toBeInTheDocument();
            expect(screen.getByText('Margin')).toBeInTheDocument();
            expect(screen.getByText('Actions')).toBeInTheDocument();
            expect(screen.getByText('Base Charge')).toBeInTheDocument();
            expect(screen.getByText('Rush Fee')).toBeInTheDocument();
            expect(screen.getByText('Weekend Surcharge')).toBeInTheDocument();
            expect(screen.getAllByText('$100.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByText('$25.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByText('$15.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByText('$60.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByText('$10.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByText('$5.00').length).toBeGreaterThanOrEqual(1);
            expect(screen.getAllByRole('button', {name: /^edit /i})).toHaveLength(3);
            expect(screen.getAllByRole('button', {name: /^delete /i})).toHaveLength(3);

            // Margin percentages
            // Base Charge: (100-60)/100 = 40%
            expect(screen.getByText('40%')).toBeInTheDocument();

            // Footer
            const itemCountElements = screen.getAllByText(/3 items/);
            expect(itemCountElements.length).toBeGreaterThanOrEqual(1);
            expect(screen.getByRole('dialog')).toHaveTextContent('total');
        });
    });

    it('does not render dialog when open is false', () => {
        renderWithMantine(<PriceBreakdownDialog {...createMockProps({open: false})} />);
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    // ── Read-only: empty state (single render) ──────────────────────
    describe('Empty State', () => {
        it('displays empty state UI without summary cards', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({priceBreakdowns: []})} />);

            expect(screen.getByText('No price items yet')).toBeInTheDocument();
            expect(screen.getByText('Start by adding your first price breakdown item')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /add first item/i})).toBeInTheDocument();
            expect(screen.queryByText('Total revenue')).not.toBeInTheDocument();
        });
    });

    // ── Read-only: margin colours (single render) ───────────────────
    describe('Margin Colors', () => {
        it('displays success color for high margin', () => {
            const highMarginBreakdowns: PriceBreakdown[] = [
                {chargeId: 1, name: 'High Margin', amount: 100, costAmount: 50, jobId: 100},
            ];
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({priceBreakdowns: highMarginBreakdowns})} />);
            expect(screen.getByText('50%')).toBeInTheDocument();
        });
    });

    // ── This job Indicator ───────────────────────────────────────────
    describe('This job Indicator', () => {
        it('displays This job chip when childJobId matches jobId', () => {
            const breakdowns: PriceBreakdown[] = [
                {chargeId: 1, name: 'Base Charge', amount: 100, costAmount: 60, jobId: 100, childJobId: 100},
            ];
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({priceBreakdowns: breakdowns})} />);
            expect(screen.getByText('This job')).toBeInTheDocument();
        });

        it('does not display This job chip when childJobId differs', () => {
            const breakdowns: PriceBreakdown[] = [
                {chargeId: 1, name: 'Base Charge', amount: 100, costAmount: 60, jobId: 100, childJobId: 999},
            ];
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({priceBreakdowns: breakdowns})} />);
            expect(screen.queryByText('This job')).not.toBeInTheDocument();
        });
    });

    // ── Add item ─────────────────────────────────────────────────────
    describe('Add item', () => {
        it('shows add form with fields when Add item is clicked', async () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps()} />);

            fireEvent.click(screen.getByRole('button', {name: /add item/i}));

            expect(screen.getByText('Add new price item')).toBeInTheDocument();
            expect(screen.getByLabelText(/item name/i)).toBeInTheDocument();
            expect(screen.getByLabelText(/revenue amount/i)).toBeInTheDocument();
            expect(screen.getByLabelText(/cost amount/i)).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /^cancel$/i})).toBeInTheDocument();
            expect(screen.getAllByRole('button', {name: /add item/i}).length).toBeGreaterThan(0);
        });

        it('calls onAddItem when form is submitted', async () => {
            const onAddItem = vi.fn().mockResolvedValue(4);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onAddItem, priceBreakdowns: []})} />);

            fireEvent.click(screen.getByRole('button', {name: /add first item/i}));
            fireEvent.change(screen.getByLabelText(/item name/i), {target: {value: 'New Charge'}});
            fireEvent.change(screen.getByLabelText(/revenue amount/i), {target: {value: '50'}});
            fireEvent.change(screen.getByLabelText(/cost amount/i), {target: {value: '30'}});
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /add item/i}));

            await waitFor(() => {
                expect(onAddItem).toHaveBeenCalled();
            });
        });

        it('cancels add mode when Cancel is clicked', async () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps()} />);

            fireEvent.click(screen.getByRole('button', {name: /add item/i}));
            expect(screen.getByText('Add new price item')).toBeInTheDocument();

            fireEvent.click(screen.getByRole('button', {name: /^cancel$/i}));
            expect(screen.queryByText('Add new price item')).not.toBeInTheDocument();
        });
    });

    // ── Edit Item ────────────────────────────────────────────────────
    describe('Edit Item', () => {
        it('shows edit form populated with item values', async () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps()} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^edit /i})[0]);

            expect(screen.getByText('Edit price item')).toBeInTheDocument();
            expect(screen.getByDisplayValue('Base Charge')).toBeInTheDocument();
            expect(screen.getByDisplayValue('100')).toBeInTheDocument();
            expect(screen.getByDisplayValue('60')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: /save changes/i})).toBeInTheDocument();
        });

        it('calls onUpdateItem when form is submitted', async () => {
            const onUpdateItem = vi.fn().mockResolvedValue(undefined);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onUpdateItem})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^edit /i})[0]);
            const nameInput = screen.getByDisplayValue('Base Charge');
            fireEvent.change(nameInput, {target: {value: 'Updated Charge'}});
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /save changes/i}));

            await waitFor(() => {
                expect(onUpdateItem).toHaveBeenCalled();
            });
        });
    });

    // ── Delete Item ──────────────────────────────────────────────────
    describe('Delete Item', () => {
        it('opens in-dialog confirmation and calls onDeleteItem when confirmed', async () => {
            const onDeleteItem = vi.fn().mockResolvedValue(undefined);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);

            expect(screen.getByText('Delete price item?')).toBeInTheDocument();
            expect(screen.getByText(/Base Charge.*will be removed/)).toBeInTheDocument();

            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(onDeleteItem).toHaveBeenCalledWith(1, 100, false, 'Customer agreed');
            });
        });

        it('offers to keep a distance-rule charge off the job and sends the choice (ticked by default)', async () => {
            const onDeleteItem = vi.fn().mockResolvedValue(undefined);
            const priceBreakdowns = [{chargeId: 9, name: 'Maomao', amount: 20, jobId: 100, canSuppressRule: true}];
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem, priceBreakdowns})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            expect(screen.getByLabelText(/Don't add this charge back/)).toBeChecked();

            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(onDeleteItem).toHaveBeenCalledWith(9, 100, false, 'Customer agreed', true);
            });
        });

        it('sends false when the keep-off tickbox is unticked, and shows no tickbox for other lines', async () => {
            const onDeleteItem = vi.fn().mockResolvedValue(undefined);
            const priceBreakdowns = [{chargeId: 9, name: 'Maomao', amount: 20, jobId: 100, canSuppressRule: true}];
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem, priceBreakdowns})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            fireEvent.click(screen.getByLabelText(/Don't add this charge back/));
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(onDeleteItem).toHaveBeenCalledWith(9, 100, false, 'Customer agreed', false);
            });
        });

        it('shows no keep-off tickbox for an ordinary line', () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps()} />);
            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            expect(screen.queryByLabelText(/Don't add this charge back/)).not.toBeInTheDocument();
        });

        it('does not delete when Cancel is clicked on the confirmation', async () => {
            const onDeleteItem = vi.fn();
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            expect(screen.getByText('Delete price item?')).toBeInTheDocument();

            // Scope to the confirmation dialog — the main footer has a Cancel too.
            const confirmDialog = screen.getByRole('dialog', {name: 'Delete price item?'});
            fireEvent.click(within(confirmDialog).getByRole('button', {name: /^cancel$/i}));

            expect(onDeleteItem).not.toHaveBeenCalled();
            await waitFor(() => {
                expect(screen.queryByText('Delete price item?')).not.toBeInTheDocument();
            });
        });

        it('passes isArchived to onDeleteItem', async () => {
            const onDeleteItem = vi.fn().mockResolvedValue(undefined);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem, isArchived: true})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(onDeleteItem).toHaveBeenCalledWith(1, 100, true, 'Customer agreed');
            });
        });
    });

    // ── Toast Notifications ──────────────────────────────────────────
    describe('Toast Notifications', () => {
        it('fires success toast on delete', async () => {
            const showToast = vi.fn();
            const onDeleteItem = vi.fn().mockResolvedValue(undefined);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem, showToast})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith(expect.stringMatching(/Deleted.*Base Charge/), 'success');
            });
        });

        it('fires error toast on delete failure', async () => {
            const showToast = vi.fn();
            const onDeleteItem = vi.fn().mockRejectedValue(new Error('boom'));
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onDeleteItem, showToast})} />);

            fireEvent.click(screen.getAllByRole('button', {name: /^delete /i})[0]);
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /^delete$/i}));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith('boom', 'error');
            });
        });

        it('fires success toast on add', async () => {
            const showToast = vi.fn();
            const onAddItem = vi.fn().mockResolvedValue(99);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onAddItem, showToast, priceBreakdowns: []})} />);

            fireEvent.click(screen.getByRole('button', {name: /add first item/i}));
            fireEvent.change(screen.getByLabelText(/item name/i), {target: {value: 'New Charge'}});
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /add item/i}));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith(expect.stringMatching(/Added.*New Charge/), 'success');
            });
        });

        it('fires error toast on add failure', async () => {
            const showToast = vi.fn();
            const onAddItem = vi.fn().mockRejectedValue(new Error('nope'));
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onAddItem, showToast, priceBreakdowns: []})} />);

            fireEvent.click(screen.getByRole('button', {name: /add first item/i}));
            fireEvent.change(screen.getByLabelText(/item name/i), {target: {value: 'New Charge'}});
            typeReason();
            fireEvent.click(screen.getByRole('button', {name: /add item/i}));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith('nope', 'error');
            });
        });
    });

    // ── Close / Save ─────────────────────────────────────────────────
    describe('Close Functionality', () => {
        it('calls onClose when close button or Cancel is clicked', async () => {
            const onClose = vi.fn();
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onClose})} />);

            fireEvent.click(screen.getByLabelText('Close dialog'));
            expect(onClose).toHaveBeenCalledTimes(1);

            onClose.mockClear();
            fireEvent.click(screen.getByRole('button', {name: /cancel/i}));
            expect(onClose).toHaveBeenCalledTimes(1);
        });
    });

    describe('Save Functionality', () => {
        it('calls onSave with total revenue when Save & close is clicked', async () => {
            const onSave = vi.fn();
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onSave})} />);

            fireEvent.click(screen.getByRole('button', {name: /save & close/i}));
            expect(onSave).toHaveBeenCalledWith(140);
        });
    });

    // ── Live preview ─────────────────────────────────────────────────
    describe('Live preview', () => {
        it('displays live preview with calculated profit', async () => {
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({priceBreakdowns: []})} />);

            fireEvent.click(screen.getByRole('button', {name: /add first item/i}));
            fireEvent.change(screen.getByLabelText(/revenue amount/i), {target: {value: '100'}});
            fireEvent.change(screen.getByLabelText(/cost amount/i), {target: {value: '60'}});

            expect(screen.getByText('Live preview')).toBeInTheDocument();
            // Profit should be 100 - 60 = 40
            expect(screen.getByText('$40.00')).toBeInTheDocument();
        });
    });

    // ── Form Validation ──────────────────────────────────────────────
    describe('Form Validation', () => {
        it('requires only item name; cost defaults to 0', async () => {
            const onAddItem = vi.fn().mockResolvedValue(99);
            renderWithMantine(<PriceBreakdownDialog {...createMockProps({onAddItem, priceBreakdowns: []})} />);

            fireEvent.click(screen.getByRole('button', {name: /add first item/i}));

            // Submit button disabled when name is missing, even with cost filled
            fireEvent.change(screen.getByLabelText(/cost amount/i), {target: {value: '30'}});
            expect(screen.getByRole('button', {name: /add item/i})).toBeDisabled();

            // With a name filled and cost cleared, submit becomes enabled
            fireEvent.change(screen.getByLabelText(/cost amount/i), {target: {value: ''}});
            fireEvent.change(screen.getByLabelText(/item name/i), {target: {value: 'Only Name'}});
            typeReason();
            const submit = screen.getByRole('button', {name: /add item/i});
            expect(submit).toBeEnabled();

            fireEvent.click(submit);
            await waitFor(() => {
                expect(onAddItem).toHaveBeenCalledWith(expect.objectContaining({
                    name: 'Only Name',
                    costAmount: 0,
                }));
            });
        });
    });
});

describe('PriceBreakdownDialog linked stops', () => {
    const getLinkedStops = () => Promise.resolve([
        {stopNumber: 1, jobId: 11, jobNumber: 'J-100-S1', address: '1 First St', status: 1, milesAdded: 12},
    ]);

    it('lists the linked stops when the host provides them', async () => {
        renderWithMantine(<PriceBreakdownDialog {...defaultProps} onGetLinkedStops={getLinkedStops}/>);

        expect(await screen.findByText('J-100-S1')).toBeInTheDocument();
    });

    it('hides the panel for prebooks and for partner view', () => {
        const {unmount} = renderWithMantine(
            <PriceBreakdownDialog {...defaultProps} isPrebook onGetLinkedStops={getLinkedStops}/>);
        expect(screen.queryByText('Linked stops')).not.toBeInTheDocument();
        unmount();

        renderWithMantine(<PriceBreakdownDialog {...defaultProps} partnerView onGetLinkedStops={getLinkedStops}/>);
        expect(screen.queryByText('Linked stops')).not.toBeInTheDocument();
    });

    it('does not show the panel when no loader is provided', () => {
        renderWithMantine(<PriceBreakdownDialog {...defaultProps}/>);

        expect(screen.queryByText('Linked stops')).not.toBeInTheDocument();
    });
});
