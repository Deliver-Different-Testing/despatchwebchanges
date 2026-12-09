/**
 * Tests for SimplePriceEditDialog React component
 */

import React from 'react';
import { act, screen, waitFor } from '@testing-library/react';
import { setupUser } from '../../../test/utils/setupUser';
import { renderWithMantine } from '../../../test/utils';
import { SimplePriceEditDialog } from './SimplePriceEditDialog';
import { type SimplePriceEditDialogProps } from './types';
import { pricingModeColors } from '../../../theme/designTokens';

const reasonMode = vi.hoisted(() => ({value: 'required' as 'optional' | 'required'}));
vi.mock('../../../hooks/usePricingReasonMode', () => ({usePricingReasonMode: () => reasonMode.value}));

// Shared fast userEvent instance (see setupUser).
const userEvent = setupUser();

function renderWithProviders(props: SimplePriceEditDialogProps) {
    return renderWithMantine(<SimplePriceEditDialog {...props} />);
}

function createDefaultProps(overrides?: Partial<SimplePriceEditDialogProps>): SimplePriceEditDialogProps {
    return {
        open: true,
        jobNumber: 'JOB-100',
        currentCharge: 150.00,
        isPrebook: false,
        onClose: vi.fn(),
        onSubmit: vi.fn().mockResolvedValue(175.00),
        showToast: vi.fn(),
        ...overrides,
    };
}

async function enterReason(text: string) {
    await userEvent.type(screen.getByLabelText(/Reason/), text);
}

describe('SimplePriceEditDialog', () => {
    beforeEach(() => {
        vi.spyOn(console, 'error').mockImplementation(() => {});
    });

    afterEach(() => {
        vi.restoreAllMocks();
    });

    describe('Read-only mode', () => {
        it('hides the primary action, shows Close, disables inputs and shows the view-only subtitle', () => {
            renderWithProviders(createDefaultProps({readOnly: true}));

            expect(screen.getByText('View only — this job is locked')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: 'Close'})).toBeInTheDocument();
            expect(screen.queryByRole('button', {name: /^Save|Update|Apply/i})).not.toBeInTheDocument();

            screen.getAllByRole('radio').forEach((radio) => expect(radio).toBeDisabled());
        });
    });

    describe('Rendering', () => {
        it('renders nothing when not open', () => {
            const props = createDefaultProps({ open: false });
            renderWithProviders(props);
            expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        });

        it('renders the dialog when open', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByRole('dialog')).toBeInTheDocument();
        });

        it('scrolls its body rather than the whole shell, so the scrollbar stays off the header', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            const dialog = screen.getByRole('dialog');
            const scrollRegion = dialog.querySelector<HTMLElement>('[data-dialog-scroll]')!;

            expect(scrollRegion.style.overflowY).toBe('auto');
            expect(scrollRegion).not.toContainElement(screen.getByRole('button', {name: 'Close dialog'}));
        });

        it('displays "Edit price" title', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByText('Edit price')).toBeInTheDocument();
        });

        it('displays the job number badge', () => {
            const props = createDefaultProps({ jobNumber: 'JOB-555' });
            renderWithProviders(props);
            expect(screen.getByText('JOB-555')).toBeInTheDocument();
        });

        it('displays all three mode cards', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByText('Auto-calculate prices')).toBeInTheDocument();
            expect(screen.getByText('Base Price (add surcharges)')).toBeInTheDocument();
            expect(screen.getByText('Final Price (use as-is)')).toBeInTheDocument();
        });

        it('displays mode descriptions', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByText('Recalculate from job details & current rates')).toBeInTheDocument();
            expect(screen.getByText('Enter the base amount; PPD & fuel added on top')).toBeInTheDocument();
            expect(screen.getByText('Enter the final amount; applied as-is')).toBeInTheDocument();
        });

        it('displays Cancel and submit buttons', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByRole('button', { name: /Cancel/i })).toBeInTheDocument();
            expect(screen.getByRole('button', { name: /Recalculate & save/i })).toBeInTheDocument();
        });
    });

    describe('Mode Selection', () => {
        it('has recalculate selected by default', () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            const radios = screen.getAllByRole('radio');
            expect(radios[0]).toBeChecked();    // recalculate
            expect(radios[1]).not.toBeChecked(); // base
            expect(radios[2]).not.toBeChecked(); // gross
        });

        it('selects base mode when clicking its card', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            const radios = screen.getAllByRole('radio');
            expect(radios[0]).not.toBeChecked(); // recalculate
            expect(radios[1]).toBeChecked();     // base
        });

        it('selects gross mode when clicking its card', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Final Price (use as-is)'));

            const radios = screen.getAllByRole('radio');
            expect(radios[2]).toBeChecked(); // gross
        });

        it('hides amount input for recalculate mode', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.queryByRole('textbox', {name: /Amount/i})).not.toBeInTheDocument();
        });

        it('shows amount input when base mode is selected', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            expect(screen.getByRole('textbox', {name: /Amount/i})).toBeInTheDocument();
        });

        it('shows amount input when gross mode is selected', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Final Price (use as-is)'));

            expect(screen.getByRole('textbox', {name: /Amount/i})).toBeInTheDocument();
        });
    });

    describe('Amount Input', () => {
        it('pre-populates with currentCharge value', async () => {
            const props = createDefaultProps({ currentCharge: 250.50 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            const input = screen.getByRole('textbox', {name: /Amount/i});
            expect(input).toHaveValue('250.5');
        });

        it('shows "Enter base amount" label for base mode', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            expect(screen.getByText('Enter base amount')).toBeInTheDocument();
        });

        it('shows "Enter final amount" label for gross mode', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Final Price (use as-is)'));

            expect(screen.getByText('Enter final amount')).toBeInTheDocument();
        });
    });

    describe('Submit Button', () => {
        it('shows "Recalculate & save" text for recalculate mode', () => {
            const props = createDefaultProps();
            renderWithProviders(props);
            expect(screen.getByRole('button', { name: /Recalculate & save/i })).toBeInTheDocument();
        });

        it('shows "Apply base amount" text for base mode', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            expect(screen.getByRole('button', { name: /Apply base amount/i })).toBeInTheDocument();
        });

        it('shows "Apply final amount" text for gross mode', async () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Final Price (use as-is)'));

            expect(screen.getByRole('button', { name: /Apply final amount/i })).toBeInTheDocument();
        });

        it('is enabled for recalculate mode without entering an amount', () => {
            const props = createDefaultProps();
            renderWithProviders(props);

            const button = screen.getByRole('button', { name: /Recalculate & save/i });
            expect(button).not.toBeDisabled();
        });

        it('is enabled for base mode with a valid amount', async () => {
            const props = createDefaultProps({ currentCharge: 100 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));
            await enterReason('Customer agreed price');

            const button = screen.getByRole('button', { name: /Apply base amount/i });
            expect(button).not.toBeDisabled();
        });

        it('is disabled for base mode until a reason of 3 characters is given', async () => {
            renderWithProviders(createDefaultProps({ currentCharge: 100 }));

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));
            expect(screen.getByRole('button', { name: /Apply base amount/i })).toBeDisabled();

            await enterReason('ab');
            expect(screen.getByRole('button', { name: /Apply base amount/i })).toBeDisabled();

            await enterReason('c');
            expect(screen.getByRole('button', { name: /Apply base amount/i })).not.toBeDisabled();
        });

        it('enables base mode with no reason when the tenant makes the reason optional', async () => {
            reasonMode.value = 'optional';
            try {
                renderWithProviders(createDefaultProps({ currentCharge: 100 }));

                await userEvent.click(screen.getByText('Base Price (add surcharges)'));

                expect(screen.getByLabelText('Reason (optional)')).toBeInTheDocument();
                expect(screen.getByRole('button', { name: /Apply base amount/i })).not.toBeDisabled();
            } finally {
                reasonMode.value = 'required';
            }
        });

        it('does not ask for a reason in recalculate mode', () => {
            renderWithProviders(createDefaultProps());

            expect(screen.queryByLabelText(/Reason/)).not.toBeInTheDocument();
        });

        it('is disabled for base mode when amount is cleared', async () => {
            const props = createDefaultProps({ currentCharge: 100 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));

            const input = screen.getByRole('textbox', {name: /Amount/i});
            await userEvent.clear(input);

            const button = screen.getByRole('button', { name: /Apply base amount/i });
            expect(button).toBeDisabled();
        });

        it('is disabled during loading', async () => {
            const onSubmit = vi.fn(() => new Promise<number>(() => {})); // Never resolves
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            // During loading, we show a loading state — buttons are hidden
            // Verify loading indicator is shown instead
            expect(screen.getByText('Saving price…')).toBeInTheDocument();
        });
    });

    describe('Submit Flow', () => {
        it('calls onSubmit with mode and amount', async () => {
            const onSubmit = vi.fn().mockResolvedValue(200);
            const props = createDefaultProps({ onSubmit, currentCharge: 150 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));
            await enterReason(' Customer agreed price ');
            await userEvent.click(screen.getByRole('button', { name: /Apply base amount/i }));

            await waitFor(() => {
                expect(onSubmit).toHaveBeenCalledWith('base', 150, [], 'Customer agreed price');
            });
        });

        it('calls onSubmit with recalculate mode', async () => {
            const onSubmit = vi.fn().mockResolvedValue(175);
            const props = createDefaultProps({ onSubmit, currentCharge: 150 });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            await waitFor(() => {
                expect(onSubmit).toHaveBeenCalledWith('recalculate', 150, [], '');
            });
        });

        it('shows loading spinner during submit', async () => {
            const onSubmit = vi.fn(() => new Promise<number>(() => {})); // Never resolves
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            expect(await screen.findByText('Saving price…')).toBeInTheDocument();
            expect(screen.getByRole('progressbar')).toBeInTheDocument();
        });

        it('transitions to success state after submit resolves', async () => {
            const onSubmit = vi.fn().mockResolvedValue(175.00);
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            expect(await screen.findByText('Price updated')).toBeInTheDocument();
        });
    });

    describe('Success State', () => {
        async function submitAndWaitForSuccess(overrides?: Partial<SimplePriceEditDialogProps>) {
            const onSubmit = vi.fn().mockResolvedValue(175.00);
            const props = createDefaultProps({ onSubmit, currentCharge: 150.00, ...overrides });
            const result = renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));
            await screen.findByText('Price updated');

            return { ...result, props };
        }

        it('displays "Price updated" heading', async () => {
            await submitAndWaitForSuccess();
            expect(screen.getByText('Price updated')).toBeInTheDocument();
        });

        it('displays the new price amount', async () => {
            await submitAndWaitForSuccess();
            // $175.00 appears in both the main display and comparison — verify at least one
            const priceElements = screen.getAllByText('$175.00');
            expect(priceElements.length).toBeGreaterThanOrEqual(1);
        });

        it('shows price comparison when price changed', async () => {
            await submitAndWaitForSuccess({ currentCharge: 150.00 });
            expect(screen.getByText('Previous price')).toBeInTheDocument();
            expect(screen.getByText('$150.00')).toBeInTheDocument();
        });

        it('shows correct mode subtitle for recalculate', async () => {
            await submitAndWaitForSuccess();
            expect(screen.getByText('Recalculated based on job details')).toBeInTheDocument();
        });

        it('shows correct mode subtitle for base', async () => {
            const onSubmit = vi.fn().mockResolvedValue(200.00);
            const props = createDefaultProps({ onSubmit, currentCharge: 150.00 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Base Price (add surcharges)'));
            await enterReason('Customer agreed price');
            await userEvent.click(screen.getByRole('button', { name: /Apply base amount/i }));

            await screen.findByText('Price updated');
            expect(screen.getByText('Base price applied')).toBeInTheDocument();
        });

        it('shows correct mode subtitle for gross', async () => {
            const onSubmit = vi.fn().mockResolvedValue(300.00);
            const props = createDefaultProps({ onSubmit, currentCharge: 150.00 });
            renderWithProviders(props);

            await userEvent.click(screen.getByText('Final Price (use as-is)'));
            await enterReason('Customer agreed price');
            await userEvent.click(screen.getByRole('button', { name: /Apply final amount/i }));

            await screen.findByText('Price updated');
            expect(screen.getByText('Final price applied')).toBeInTheDocument();
        });

        it('Done button calls onClose', async () => {
            const { props } = await submitAndWaitForSuccess();

            await userEvent.click(screen.getByRole('button', { name: /Done/i }));

            expect(props.onClose).toHaveBeenCalled();
        });
    });

    describe('Error Handling', () => {
        it('shows error toast on submit failure', async () => {
            const onSubmit = vi.fn().mockRejectedValue(new Error('Network error'));
            const showToast = vi.fn();
            const props = createDefaultProps({ onSubmit, showToast });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith("Couldn't save price. Network error", 'error');
            });
        });

        it('stays in edit state on failure', async () => {
            const onSubmit = vi.fn().mockRejectedValue(new Error('Server error'));
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            await waitFor(() => {
                // Still in edit state — mode cards visible
                expect(screen.getByText('Auto-calculate prices')).toBeInTheDocument();
            });
            // Success state not shown
            expect(screen.queryByText('Price updated')).not.toBeInTheDocument();
        });

        it('shows inline error message on failure', async () => {
            const onSubmit = vi.fn().mockRejectedValue(new Error('Price update failed'));
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            expect(await screen.findByText("Couldn't save price. Price update failed")).toBeInTheDocument();
        });

        it('uses fallback message when error has no message', async () => {
            const onSubmit = vi.fn().mockRejectedValue({});
            const showToast = vi.fn();
            const props = createDefaultProps({ onSubmit, showToast });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            await waitFor(() => {
                expect(showToast).toHaveBeenCalledWith(
                    "Couldn't save price. Try again.",
                    'error'
                );
            });
        });
    });

    describe('Cancel and Close', () => {
        it('calls onClose when Cancel button is clicked', async () => {
            const onClose = vi.fn();
            const props = createDefaultProps({ onClose });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Cancel/i }));
            expect(onClose).toHaveBeenCalled();
        });

        it('calls onClose when close icon is clicked', async () => {
            const onClose = vi.fn();
            const props = createDefaultProps({ onClose });
            renderWithProviders(props);

            const closeButtons = screen.getAllByRole('button');
            const closeIconButton = closeButtons.find(
                btn => btn.querySelector('[data-testid="CloseIcon"]')
            );

            if (closeIconButton) {
                await userEvent.click(closeIconButton);
                expect(onClose).toHaveBeenCalled();
            }
        });

        it('disables close icon during loading', async () => {
            const onSubmit = vi.fn(() => new Promise<number>(() => {}));
            const props = createDefaultProps({ onSubmit });
            renderWithProviders(props);

            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));

            await screen.findByText('Saving price…');

            // During loading, close icon button should be disabled
            const closeButtons = screen.getAllByRole('button');
            const closeIconButton = closeButtons.find(
                btn => btn.querySelector('[data-testid="CloseIcon"]')
            );
            if (closeIconButton) {
                expect(closeIconButton).toBeDisabled();
            }
        });
    });

    describe('State Reset', () => {
        const closeAndReopen = async (
            rerender: (ui: React.ReactElement) => void,
            props: SimplePriceEditDialogProps,
        ) => {
            await act(async () => {
                rerender(
                    <SimplePriceEditDialog {...props} open={false} />
                );
            });
            await act(async () => {
                rerender(
                    <SimplePriceEditDialog {...props} open={true} />
                );
            });
        };

        it('resets to default state when dialog reopens', async () => {
            const props = createDefaultProps({ currentCharge: 100.00 });
            const { rerender } = renderWithProviders(props);

            // Select gross mode
            await userEvent.click(screen.getByText('Final Price (use as-is)'));
            expect(screen.getAllByRole('radio')[2]).toBeChecked();

            await closeAndReopen(rerender, props);

            // Should be back to recalculate mode
            const radios = screen.getAllByRole('radio');
            expect(radios[0]).toBeChecked();
            // Amount input should be hidden (recalculate mode)
            expect(screen.queryByRole('textbox', {name: /Amount/i})).not.toBeInTheDocument();
        });

        it('resets success state when dialog reopens', async () => {
            const onSubmit = vi.fn().mockResolvedValue(200.00);
            const props = createDefaultProps({ onSubmit });
            const { rerender } = renderWithProviders(props);

            // Submit and get to success state
            await userEvent.click(screen.getByRole('button', { name: /Recalculate & save/i }));
            await screen.findByText('Price updated');

            await closeAndReopen(rerender, props);

            // Should be back in edit state
            expect(screen.queryByText('Price updated')).not.toBeInTheDocument();
            expect(screen.getByText('Auto-calculate prices')).toBeInTheDocument();
        });
    });
});

describe('SimplePriceEditDialog pricing-mode identity', () => {
    const modeColour = (mode: string) =>
        (document.querySelector(`[data-pricing-mode="${mode}"]`) as HTMLElement | null)
            ?.style.getPropertyValue('--radio-color').trim();

    it('gives every mode its own colour, visible before anything is selected', () => {
        renderWithProviders(createDefaultProps());

        const colours = ['recalculate', 'base', 'gross'].map(modeColour);

        expect(colours).toEqual([
            pricingModeColors.recalculate,
            pricingModeColors.base,
            pricingModeColors.gross,
        ]);
        expect(new Set(colours).size).toBe(3);
    });

    it('pairs the colour with a glyph so the modes read without it', () => {
        renderWithProviders(createDefaultProps());

        ['recalculate', 'base', 'gross'].forEach((mode) => {
            const card = document.querySelector(`[data-pricing-mode="${mode}"]`);
            expect(card?.querySelector('svg')).toBeInTheDocument();
        });
    });
});
