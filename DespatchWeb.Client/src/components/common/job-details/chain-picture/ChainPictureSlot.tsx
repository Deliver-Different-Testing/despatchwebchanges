import React, {useMemo} from 'react';
import type {IJob} from '../JobDetails.types';
import {chainFromJobs} from './chain/buildChain';
import {JobsOnly} from './JobsOnly';
import {useJobChainPictureSetting} from './useJobChainPictureSetting';

interface ChainPictureSlotProps {
    sortedRelatedJobs: IJob[];
    selectedTabIndex: number;
    onTabChange: (index: number) => void;
}

export const ChainPictureSlot: React.FC<ChainPictureSlotProps> = ({sortedRelatedJobs, selectedTabIndex, onTabChange}) => {
    const enabled = useJobChainPictureSetting();
    const model = useMemo(
        () => (enabled && sortedRelatedJobs.length ? chainFromJobs(sortedRelatedJobs) : null),
        [enabled, sortedRelatedJobs],
    );
    if (!model) return null;

    const family = sortedRelatedJobs.length > 1;
    const selectedJob = family && selectedTabIndex > 0 ? sortedRelatedJobs[selectedTabIndex] : undefined;
    return (
        <JobsOnly
            model={model}
            selectedLegId={selectedJob ? `leg-${selectedJob.id}` : null}
            onSelectLeg={legId => {
                if (!family) return;
                const idx = legId ? sortedRelatedJobs.findIndex(j => `leg-${j.id}` === legId) : 0;
                onTabChange(idx < 0 ? 0 : idx);
            }}
        />
    );
};
