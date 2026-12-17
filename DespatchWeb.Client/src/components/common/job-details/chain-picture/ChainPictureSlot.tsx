import React, {useMemo} from 'react';
import {useQuery} from '@tanstack/react-query';
import {getJobChainExtras} from '../../../../api/jobApi';
import type {IJob} from '../JobDetails.types';
import {chainFromJobs} from './chain/buildChain';
import {extrasFromApi} from './chain/extrasFromApi';
import {JobsOnly} from './JobsOnly';
import {useJobChainPictureSetting} from './useJobChainPictureSetting';

interface ChainPictureSlotProps {
    sortedRelatedJobs: IJob[];
    selectedTabIndex: number;
    onTabChange: (index: number) => void;
}

export const ChainPictureSlot: React.FC<ChainPictureSlotProps> = ({sortedRelatedJobs, selectedTabIndex, onTabChange}) => {
    const enabled = useJobChainPictureSetting();
    const parent = sortedRelatedJobs[0];
    const {data: extras} = useQuery({
        queryKey: ['job-chain-extras', parent?.id],
        queryFn: ({signal}) => getJobChainExtras(parent!.id, {signal}),
        enabled: enabled && !!parent && !parent.isArchived,
        staleTime: 60_000,
    });
    const model = useMemo(
        () => (enabled && sortedRelatedJobs.length ? chainFromJobs(sortedRelatedJobs, extras ? extrasFromApi(extras) : undefined) : null),
        [enabled, sortedRelatedJobs, extras],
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
