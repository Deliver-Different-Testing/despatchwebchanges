import {beforeEach, describe, expect, it, vi} from 'vitest';
import {screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {renderWithProviders} from '../../../../test/utils';
import {createMockJob} from '../__testUtils__/mockJob';
import {ChainPictureSlot} from './ChainPictureSlot';

let enabled = false;
vi.mock('./useJobChainPictureSetting', () => ({useJobChainPictureSetting: () => enabled}));

const family = [
    createMockJob({id: 1, jobNo: 'J-1'}),
    createMockJob({id: 2, jobNo: 'J-1LHP'}),
    createMockJob({id: 3, jobNo: 'J-1LH1'}),
    createMockJob({id: 4, jobNo: 'J-1DEL'}),
];

describe('ChainPictureSlot', () => {
    beforeEach(() => {
        enabled = false;
    });

    it('renders nothing when the setting is off', () => {
        renderWithProviders(
            <ChainPictureSlot sortedRelatedJobs={family} selectedTabIndex={0} onTabChange={vi.fn()} />,
        );
        expect(screen.queryByLabelText('This delivery, job by job')).toBeNull();
    });

    it('opens the clicked job tab when the setting is on', async () => {
        enabled = true;
        const onTabChange = vi.fn();
        renderWithProviders(
            <ChainPictureSlot sortedRelatedJobs={family} selectedTabIndex={0} onTabChange={onTabChange} />,
        );

        await userEvent.click(screen.getByRole('button', {name: /job J-1LH1/}));

        expect(onTabChange).toHaveBeenCalledWith(2);
    });
});
