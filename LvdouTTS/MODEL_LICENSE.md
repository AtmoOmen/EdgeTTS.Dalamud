# 模型授权 / Model licensing

本仓库的 MIT 许可证适用于源码及相关文档，不适用于模型权重、训练语料或其他第三方数据。此说明同样适用于 `models/` 和 `web/models/` 中的模型及其副本。

## 语音模型 / Voice models

语音模型使用标贝 BZNSYP（CSMSC）语料训练。按照 [标贝公开的语料使用条款](https://www.data-baker.com/en/datasets/freeDatasets/)，该语料仅限非商业用途。

在作者有权授权的范围内，语音模型可用于非商业用途，并可修改及再分发，须保留本说明及来源声明。第三方权利及语料条款仍然适用；本说明不代表标贝对训练产物商用或再分发的授权。商业用途请另行确认相关权利和授权。

The voice models are trained on DataBaker's BZNSYP (CSMSC) corpus, which is provided for non-commercial use. To the extent of the author's rights, non-commercial use, modification and redistribution of the voice models are permitted, provided that this notice and attribution are retained. Third-party rights and dataset terms remain applicable. This notice does not represent DataBaker's permission for commercial use or redistribution of trained weights. Commercial use requires separate clearance of the relevant rights.

## 拼音模型 / G2P model

汉字转拼音模型（`.zg2u`）同样使用了标贝 BZNSYP 的文本与拼音标注，并结合 [pypinyin](https://github.com/mozillazg/python-pinyin) 词典构建。与语音模型适用相同的非商业使用、修改及再分发条件，并保留相关第三方许可和来源声明。

The G2P model (`.zg2u`) is built using BZNSYP text and pronunciation annotations together with the pypinyin dictionary. It follows the same non-commercial use, modification and redistribution conditions as the voice models, subject to applicable third-party rights and attribution requirements.
