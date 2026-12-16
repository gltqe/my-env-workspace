# 在线版本清单格式（v1）

MyEnv 的版本列表与下载地址全部来自在线 JSON 清单，程序本身不再内置具体版本号。
仓库中的 [`catalog/download-catalog.json`](../catalog/download-catalog.json) 是两份内置清单源的统一维护文件，
上传到 GitHub / Gitee 仓库后，MyEnv 会在启动后从对应地址读取。

## 格式版本

```json
{
  "schemaVersion": 1,
  "components": [
    {
      "id": "nginx",
      "versions": [
        {
          "version": "1.30.6",
          "downloadUrl": "https://nginx.org/download/nginx-1.30.6.zip",
          "fileName": "nginx-1.30.6.zip"
        }
      ]
    }
  ]
}
```

- `schemaVersion`：必填整数，当前固定为 `1`。不认识的版本号会导致整份清单被拒绝。
- `components`：必填数组；每个组件对象包含 `id` 和 `versions`。
- 数组顺序就是安装页的版本展示顺序，维护时建议把新版本放在前面。

## 字段说明

### 组件对象

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `id` | string | 是 | 组件 ID，必须是下列已知 ID 之一；未知 ID 会被忽略，便于以后扩展新组件时旧版本程序仍能读取。 |
| `versions` | array | 是 | 版本条目数组，可以为空数组 `[]`。 |

当前支持的组件 ID：

| ID | 组件 | 类别 |
| --- | --- | --- |
| `nginx` | Nginx | 服务 |
| `mysql` | MySQL | 服务 |
| `postgresql` | PostgreSQL | 服务 |
| `redis` | Redis | 服务 |
| `java-openjdk` | OpenJDK | 语言 |
| `java-oracle` | OracleJDK | 语言 |
| `java-zulu` | ZuluJDK | 语言 |
| `javascript` | Node.js | 语言 |

### 版本条目

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `version` | string | 是 | 版本号，同时用作安装目录名。必须是非空的安全单段名称：长度不超过 128，不能包含路径分隔符、非法文件名字符或通配符，不能是 `.` / `..`，不能以 `.` 或空格结尾。同一组件内版本号不能重复（不区分大小写）。 |
| `downloadUrl` | string | 是 | 安装包的原始 `http` / `https` 绝对地址。不要在这里预先写代理地址，程序会按 GitHub 代理设置决定是否改写。 |
| `fileName` | string | 是 | 保存在下载缓存中的文件名，只能是**不带目录**的文件名，并且扩展名必须是 `.zip`、`.tar.gz` 或 `.tgz`。 |
| `npmVersion` | string | 否 | Node.js 版本自带的 npm 版本号，仅 `javascript` 组件使用。 |

## 校验规则与兼容约定

- 文件必须是 UTF-8 编码的合法 JSON；允许 UTF-8 BOM；大小不超过 2 MB。
- 不支持 JSON 注释和尾随逗号。
- 整份校验失败时清单**不部分生效**，错误信息会指出组件 ID、版本序号和原因。
- 未知字段会被忽略；新增可选字段不会提升 `schemaVersion`，只有破坏现有字段含义或结构时才提升版本号。
- 当前组件 ID 的清单中出现格式错误（如缺少 `downloadUrl`、重复版本号、非法文件名）会使整份清单失效；未知组件 ID 则直接忽略（其内部字段不做校验）。
- 清理缓存或数据根目录时不会删除清单缓存；缓存位于 `config/download-catalog-cache.json`，会被启动后的在线刷新覆盖。

## 内置清单来源

| 来源 | 地址 |
| --- | --- |
| GitHub 默认 | `https://raw.githubusercontent.com/gltqe/my-env-workspace/master/catalog/download-catalog.json` |
| Gitee | `https://gitee.com/gltqe/my-env-workspace/raw/master/catalog/download-catalog.json` |

在“设置 → 下载配置”中可以选择来源、填写自定义在线地址或选择本地 JSON 文件。
开启“使用 GitHub 代理”后，托管在 GitHub 的清单地址和 GitHub 安装包地址会加上代理前缀；
Gitee、本地文件和非 GitHub 自定义地址保持直连。安装任务在创建时冻结最终下载地址，
之后切换代理或刷新清单不影响已经创建、暂停或重试中的任务。

## 发布方法

1. 修改仓库根目录的 `catalog/download-catalog.json`，保持 UTF-8 编码和上述 v1 格式。
2. 提交并推送到 GitHub / Gitee 的 `master` 分支，文件路径必须是 `catalog/download-catalog.json`。
3. 用户端可在“设置 → 下载配置”点击“刷新”立即生效；应用启动后也会在后台自动刷新一次。
4. 如果修改了仓库地址或分支，记得同步修改程序中的两个内置 URL，或改用自定义地址。
