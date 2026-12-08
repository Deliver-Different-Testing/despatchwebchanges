import React from 'react';
import {screen, waitFor} from '@testing-library/react';
import {setupUser} from '../../../test/utils/setupUser';
import {renderWithMantine} from '../../../test/utils';
import {EditMilesDialog} from './EditMilesDialog';
import type {EditMilesDialogProps} from './types';

const reasonMode = vi.hoisted(() => ({value: 'required' as 'optional' | 'required'}));
vi.mock('../../../hooks/usePricingReasonMode', () => ({usePricingReasonMode: () => reasonMode.value}));

function renderDialog(overrides?: Partial<EditMilesDialogProps>) {
    const props: EditMilesDialogProps = {
        open: true,
        jobNumber: 'J-100',
        miles: 100,
        isManual: false,
        onClose: vi.fn(),
        onSubmit: vi.fn().mockResolvedValue(undefined),
        showToast: vi.fn(),
        ...overrides,
    };
    renderWithMantine(<EditMilesDialog {...props}/>);
    return props;
}

async function enterMilesAndReason(user: ReturnType<typeof setupUser>, miles: string, reason: string) {
    const milesInput = screen.getByRole('textbox', {name: 'Miles'});
    await user.clear(milesInput);
    await user.type(milesInput, miles);
    await user.type(screen.getByLabelText(/Reason/), reason);
}

describe('EditMilesDialog', () => {
    afterEach(() => {
        reasonMode.value = 'required';
    });

    it('lets Save through with no reason when the tenant makes the reason optional', async () => {
        reasonMode.value = 'optional';
        const user = setupUser();
        renderDialog();

        await user.clear(screen.getByRole('textbox', {name: 'Miles'}));
        await user.type(screen.getByRole('textbox', {name: 'Miles'}), '90');

        expect(screen.getByLabelText('Reason (optional)')).toBeInTheDocument();
        expect(screen.getByRole('button', {name: 'Save miles'})).toBeEnabled();
    });

    it('shows kilometres for non-US tenants', () => {
        renderDialog({miles: 92, isManual: true, unit: 'km'});

        expect(screen.getByText(/92\.0 km \(entered manually\)/)).toBeInTheDocument();
        expect(screen.getByRole('textbox', {name: 'Kilometres'})).toBeInTheDocument();
    });

    it('words the labels as distance for non-US tenants', () => {
        renderDialog({unit: 'km'});

        expect(screen.getByRole('button', {name: 'Save distance'})).toBeInTheDocument();
        expect(screen.getByText(/Rate is recalculated from this distance/)).toBeInTheDocument();
    });

    it('shows how the current miles were produced', () => {
        renderDialog({miles: 92, isManual: true});

        expect(screen.getByText(/92\.0 miles \(entered manually\)/)).toBeInTheDocument();
    });

    it('keeps Save disabled until a reason of at least 3 characters is given', async () => {
        const user = setupUser();
        renderDialog();

        await user.clear(screen.getByRole('textbox', {name: 'Miles'}));
        await user.type(screen.getByRole('textbox', {name: 'Miles'}), '90');
        expect(screen.getByRole('button', {name: 'Save miles'})).toBeDisabled();

        await user.type(screen.getByLabelText(/Reason/), 'ab');
        expect(screen.getByRole('button', {name: 'Save miles'})).toBeDisabled();

        await user.type(screen.getByLabelText(/Reason/), 'c');
        expect(screen.getByRole('button', {name: 'Save miles'})).toBeEnabled();
    });

    it('does not count surrounding whitespace towards the reason', async () => {
        const user = setupUser();
        renderDialog();

        await enterMilesAndReason(user, '90', '  a ');

        expect(screen.getByRole('button', {name: 'Save miles'})).toBeDisabled();
    });

    it('submits the typed miles with the trimmed reason', async () => {
        const user = setupUser();
        const props = renderDialog();

        await enterMilesAndReason(user, '92.5', ' Customer agreed route ');
        await user.click(screen.getByRole('button', {name: 'Save miles'}));

        await waitFor(() => expect(props.onSubmit).toHaveBeenCalledWith(92.5, 'Customer agreed route'));
    });

    it('accepts zero as an explicit value', async () => {
        const user = setupUser();
        const props = renderDialog();

        await enterMilesAndReason(user, '0', 'Same-site move');
        await user.click(screen.getByRole('button', {name: 'Save miles'}));

        await waitFor(() => expect(props.onSubmit).toHaveBeenCalledWith(0, 'Same-site move'));
    });

    it('offers revert only when the miles are manual, and submits null', async () => {
        const user = setupUser();
        const props = renderDialog({miles: 92, isManual: true});

        const revert = screen.getByRole('button', {name: 'Revert to calculated'});
        expect(revert).toBeDisabled();

        await user.type(screen.getByLabelText(/Reason/), 'Entered in error');
        await user.click(revert);

        await waitFor(() => expect(props.onSubmit).toHaveBeenCalledWith(null, 'Entered in error'));
    });

    it('does not offer revert for calculated miles', () => {
        renderDialog({isManual: false});

        expect(screen.queryByRole('button', {name: 'Revert to calculated'})).not.toBeInTheDocument();
    });

    it('toasts the error and stays open when the save fails', async () => {
        const user = setupUser();
        const props = renderDialog({onSubmit: vi.fn().mockRejectedValue(new Error('boom'))});

        await enterMilesAndReason(user, '90', 'Some reason');
        await user.click(screen.getByRole('button', {name: 'Save miles'}));

        await waitFor(() => expect(props.showToast).toHaveBeenCalledWith(expect.stringContaining("Couldn't save miles"), 'error'));
        expect(props.onClose).not.toHaveBeenCalled();
    });

    it('is view-only when read-only', () => {
        renderDialog({readOnly: true});

        expect(screen.queryByRole('button', {name: 'Save miles'})).not.toBeInTheDocument();
        expect(screen.getByRole('button', {name: 'Close'})).toBeInTheDocument();
    });

    it('shows a two-decimal figure without rounding it', () => {
        renderDialog({miles: 7.25, isManual: true});

        expect(screen.getByText(/7\.25 miles \(entered manually\)/)).toBeInTheDocument();
    });

    it('labels the billed-miles variant of a stop and describes the default as the calculated detour', () => {
        renderDialog({variant: 'stopBilled', miles: 4});

        expect(screen.getByText('Stop miles')).toBeInTheDocument();
        expect(screen.getByText('Billed on')).toBeInTheDocument();
        expect(screen.getByText(/4\.0 miles \(calculated detour\)/)).toBeInTheDocument();
    });

    it('labels the driver-pay variant, shows the unit and reverts to the billed miles', async () => {
        const user = setupUser();
        const props = renderDialog({variant: 'stopDriverPay', miles: 2.5, isManual: true, unitLabel: 'km'});

        expect(screen.getByText('Driver pay miles')).toBeInTheDocument();
        expect(screen.getByText(/2.5 km \(entered manually\)/)).toBeInTheDocument();
        await user.type(screen.getByLabelText(/Reason/), 'Back to default');
        await user.click(screen.getByRole('button', {name: 'Revert to billed miles'}));

        await waitFor(() => expect(props.onSubmit).toHaveBeenCalledWith(null, 'Back to default'));
    });

    it('submits a two-decimal figure for a stop with the trimmed reason', async () => {
        const user = setupUser();
        const props = renderDialog({variant: 'stopBilled'});

        await enterMilesAndReason(user, '7.25', '  Off route ');
        await user.click(screen.getByRole('button', {name: 'Save miles'}));

        await waitFor(() => expect(props.onSubmit).toHaveBeenCalledWith(7.25, 'Off route'));
    });
});
