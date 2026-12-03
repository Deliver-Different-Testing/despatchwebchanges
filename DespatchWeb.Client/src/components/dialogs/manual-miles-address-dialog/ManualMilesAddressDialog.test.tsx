import React from 'react';
import {screen} from '@testing-library/react';
import {ManualMilesAddressDialog} from './ManualMilesAddressDialog';
import {renderWithMantine} from '../../../test/utils';
import {setupUser} from '../../../test/utils/setupUser';

const props = {open: true, jobNumber: 'J-100', miles: 92, unit: 'miles' as const};

describe('ManualMilesAddressDialog', () => {
    it('names the job and its manual miles', () => {
        renderWithMantine(<ManualMilesAddressDialog {...props} onKeep={vi.fn()} onLookUp={vi.fn()}/>);
        expect(screen.getByText(/J-100 is priced on 92\.0 miles/)).toBeInTheDocument();
    });

    it('keeps the miles', async () => {
        const user = setupUser();
        const onKeep = vi.fn();
        const onLookUp = vi.fn();
        renderWithMantine(<ManualMilesAddressDialog {...props} onKeep={onKeep} onLookUp={onLookUp}/>);
        await user.click(screen.getByRole('button', {name: 'Keep manual miles'}));
        expect(onKeep).toHaveBeenCalledTimes(1);
        expect(onLookUp).not.toHaveBeenCalled();
    });

    it('looks the miles up again', async () => {
        const user = setupUser();
        const onKeep = vi.fn();
        const onLookUp = vi.fn();
        renderWithMantine(<ManualMilesAddressDialog {...props} onKeep={onKeep} onLookUp={onLookUp}/>);
        await user.click(screen.getByRole('button', {name: 'Look up again'}));
        expect(onLookUp).toHaveBeenCalledTimes(1);
        expect(onKeep).not.toHaveBeenCalled();
    });

    it('says kilometres for a non-US tenant', () => {
        renderWithMantine(<ManualMilesAddressDialog {...props} unit="km" onKeep={vi.fn()} onLookUp={vi.fn()}/>);
        expect(screen.getByText(/92\.0 km/)).toBeInTheDocument();
    });
});
