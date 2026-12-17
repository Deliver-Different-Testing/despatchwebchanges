import {useEffect, useState} from 'react';
import {isJobChainPictureEnabled, loadJobChainPictureSettingFromServer} from '../../../../utils/jobChainPictureSettings';

export function useJobChainPictureSetting(): boolean {
    const [enabled, setEnabled] = useState<boolean>(isJobChainPictureEnabled);

    useEffect(() => {
        let cancelled = false;
        void loadJobChainPictureSettingFromServer().then(
            () => {
                if (!cancelled) setEnabled(isJobChainPictureEnabled());
            },
            () => undefined,
        );
        return () => {
            cancelled = true;
        };
    }, []);

    return enabled;
}
