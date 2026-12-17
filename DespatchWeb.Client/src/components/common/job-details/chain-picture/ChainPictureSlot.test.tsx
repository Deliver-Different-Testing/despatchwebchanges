import {beforeEach, describe, expect, it, vi} from 'vitest';
import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {renderWithProviders} from '../../../../test/utils';
import {createMockJob} from '../__testUtils__/mockJob';
import {ChainPictureSlot} from './ChainPictureSlot';
import {getJobChainExtras} from '../../../../api/jobApi';

let enabled = false;
vi.mock('./useJobChainPictureSetting', () => ({useJobChainPictureSetting: () => enabled}));
vi.mock('../../../../api/jobApi', () => ({getJobChainExtras: vi.fn()}));

const family = [
    createMockJob({id: 1, jobNo: 'J-1'}),
    createMockJob({id: 2, jobNo: 'J-1LHP'}),
    createMockJob({id: 3, jobNo: 'J-1LH1'}),
    createMockJob({id: 4, jobNo: 'J-1DEL'}),
];

describe('ChainPictureSlot', () => {
    beforeEach(() => {
        enabled = false;
        vi.mocked(getJobChainExtras).mockReset().mockResolvedValue([]);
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

    it('asks for the extras of the parent job only when the setting is on', async () => {
        enabled = true;
        renderWithProviders(<ChainPictureSlot sortedRelatedJobs={family} selectedTabIndex={0} onTabChange={vi.fn()} />);

        await waitFor(() => expect(getJobChainExtras).toHaveBeenCalledWith(1, expect.anything()));
    });

    it('does not fetch extras when the setting is off or the job is archived', () => {
        renderWithProviders(<ChainPictureSlot sortedRelatedJobs={family} selectedTabIndex={0} onTabChange={vi.fn()} />);
        enabled = true;
        renderWithProviders(
            <ChainPictureSlot sortedRelatedJobs={[createMockJob({id: 9, isArchived: true})]} selectedTabIndex={0} onTabChange={vi.fn()} />,
        );

        expect(getJobChainExtras).not.toHaveBeenCalled();
    });
});
