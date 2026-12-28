import type { PageNode } from '../api'

/** Shows each page under the page where it was first found, with its Domain Link Ratio. */
export function PageTree({ root }: { root: PageNode }) {
  return (
    <>
      <p>
        <small>
          The Domain Link Ratio is the share of a page's links that stay on the same site, from 0 to 1. Each page
          appears once, under the page where it was first found.
        </small>
      </p>
      <ul className="tree">
        <TreeItem page={root} siteOrigin={new URL(root.url).origin} />
      </ul>
    </>
  )
}

function TreeItem({ page, siteOrigin }: { page: PageNode; siteOrigin: string }) {
  if (page.children.length === 0) {
    return (
      <li>
        <PageRow page={page} siteOrigin={siteOrigin} />
      </li>
    )
  }

  return (
    <li>
      <details open>
        <summary>
          <PageRow page={page} siteOrigin={siteOrigin} />
        </summary>
        <ul>
          {page.children.map((child) => (
            <TreeItem key={child.url} page={child} siteOrigin={siteOrigin} />
          ))}
        </ul>
      </details>
    </li>
  )
}

function PageRow({ page, siteOrigin }: { page: PageNode; siteOrigin: string }) {
  return (
    <span className="page-row">
      <a href={page.url} target="_blank" rel="noreferrer">
        {shorten(page, siteOrigin)}
      </a>
      {page.status === 'Failed' ? (
        <span className="error">Failed: {page.statusReason}</span>
      ) : (
        <span>
          <strong>{page.domainLinkRatio.toFixed(2)}</strong>{' '}
          <small>
            ({page.internalLinkCount} of {page.totalLinkCount} links)
          </small>
        </span>
      )}
    </span>
  )
}

/** Below the starting page, leaves out "https://example.com" when it is the same as the starting page's. */
function shorten(page: PageNode, siteOrigin: string) {
  const isStartingPage = page.depth === 0
  return !isStartingPage && page.url.startsWith(siteOrigin + '/') ? page.url.slice(siteOrigin.length) : page.url
}
