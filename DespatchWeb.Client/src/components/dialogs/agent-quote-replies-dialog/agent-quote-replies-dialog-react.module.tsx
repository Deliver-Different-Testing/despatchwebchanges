import React from 'react';
import {AgentQuoteRepliesDialog, type AgentQuoteRepliesDialogProps} from './AgentQuoteRepliesDialog';
import {ReactQueryProvider} from '../../../api';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {createDialogHost} from '../../../utils/reactDialogHost';
import type {ToastService} from '../../../services/toastTypes';

export type OpenAgentQuoteRepliesDialogOptions = Pick<AgentQuoteRepliesDialogProps, 'jobId' | 'jobNo'>;

const host = createDialogHost<OpenAgentQuoteRepliesDialogOptions, void>({
    containerId: 'react-agent-quote-replies-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <ReactQueryProvider>
            <AgentQuoteRepliesDialog {...payload} open={open} onClose={() => close()} showToast={showToast}/>
        </ReactQueryProvider>
    ),
});

export function openAgentQuoteRepliesDialog(options: OpenAgentQuoteRepliesDialogOptions, toastService?: ToastService): Promise<void> {
    return host.open(options, toastService);
}

export const reactAgentQuoteRepliesDialog = {
    open: openAgentQuoteRepliesDialog,
};
