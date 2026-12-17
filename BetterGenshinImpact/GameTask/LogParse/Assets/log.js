document.addEventListener('DOMContentLoaded', function() {
    document.querySelectorAll('th').forEach(function(th) {
        th.removeAttribute('onclick');
        th.addEventListener('click', function() {
            const table = this.closest('table');
            const columnIndex = Array.from(this.parentNode.children).indexOf(this);
            const sortType = this.getAttribute('data-sort-type') || 'string';
            sortTable(table, columnIndex, sortType);
        });
    });
});

function getCellValue(row, columnIndex, sortType) {
    try {
        if (!row || !row.cells || columnIndex >= row.cells.length) {
            return sortType === 'number' || sortType === 'date' ? 0 : '';
        }

        const cell = row.cells[columnIndex];
        if (!cell) return sortType === 'number' || sortType === 'date' ? 0 : '';

        // Use the data-sort attribute value first
        const sortValue = cell.getAttribute('data-sort');
        if (sortValue !== null) {
            return sortType === 'number' || sortType === 'date' ? parseFloat(sortValue) : sortValue;
        }

        const value = cell.textContent ? cell.textContent.trim() : '';

        // Convert values ​​based on sort type
        if (sortType === 'number') {
            // Extract numeric part
            const numMatch = value.match(/[\d\.]+/);
            return numMatch ? parseFloat(numMatch[0]) : 0;
        } else if (sortType === 'date') {
            // Modify date parsing logic, giving priority to yyyy-MM-dd format
            if (!value) return 0;

            // Try parsing yyyy-MM-dd format
            const dateOnlyMatch = value.match(/^(\d{4})-(\d{2})-(\d{2})$/);
            if (dateOnlyMatch) {
                const year = parseInt(dateOnlyMatch[1]);
                const month = parseInt(dateOnlyMatch[2]) - 1; // Month starts from 0
                const day = parseInt(dateOnlyMatch[3]);
                return new Date(year, month, day).getTime();
            }

            // Try parsing the standard datetime format yyyy-MM-dd HH:mm:ss
            const dateTimeMatch = value.match(/(\d{4})-(\d{2})-(\d{2}) (\d{2}):(\d{2}):(\d{2})/);
            if (dateTimeMatch) {
                const year = parseInt(dateTimeMatch[1]);
                const month = parseInt(dateTimeMatch[2]) - 1; // Month starts from 0
                const day = parseInt(dateTimeMatch[3]);
                const hour = parseInt(dateTimeMatch[4]);
                const minute = parseInt(dateTimeMatch[5]);
                const second = parseInt(dateTimeMatch[6]);
                return new Date(year, month, day, hour, minute, second).getTime();
            }

            // If it cannot be parsed, try using the Date constructor directly
            return new Date(value).getTime() || 0;
        } else if (sortType === 'time') {
            // Handle time format (hours, minutes, seconds)
            let seconds = 0;
            if (value.includes('小时')) {
                const hoursMatch = value.match(/(\d+)小时/);
                if (hoursMatch) {
                    seconds += parseInt(hoursMatch[1]) * 3600;
                }
            }
            if (value.includes('分钟')) {
                const minutesMatch = value.match(/(\d+)分钟/);
                if (minutesMatch) {
                    seconds += parseInt(minutesMatch[1]) * 60;
                }
            }
            if (value.includes('秒')) {
                const secondsMatch = value.match(/([\d\.]+)秒/);
                if (secondsMatch) {
                    seconds += parseFloat(secondsMatch[1]);
                }
            }
            return seconds;
        }
        return value;
    } catch (e) {
        console.error('获取单元格值时出错:', e);
        return sortType === 'number' || sortType === 'date' ? 0 : '';
    }
}

function sortTable(table, columnIndex, sortType) {
    let loadingDiv = null;
    let loadingTimer = null;

    try {
        if (!table) return;
        const tbody = table.querySelector('tbody');
        if (!tbody) return;

        // Create prompt in sort, but don't show it immediately
        loadingDiv = document.createElement('div');
        loadingDiv.style.position = 'fixed';
        loadingDiv.style.top = '50%';
        loadingDiv.style.left = '50%';
        loadingDiv.style.transform = 'translate(-50%, -50%)';
        loadingDiv.style.padding = '20px';
        loadingDiv.style.background = 'rgba(0,0,0,0.7)';
        loadingDiv.style.color = 'white';
        loadingDiv.style.borderRadius = '5px';
        loadingDiv.style.zIndex = '1000';
        loadingDiv.textContent = '排序中，请稍候...';

        // Set a delayed display prompt, which will only be displayed if the sorting exceeds 500 milliseconds.
        loadingTimer = setTimeout(function() {
            document.body.appendChild(loadingDiv);
        }, 1000);

        // Use setTimeout to give the UI a chance to update
        setTimeout(function() {
            try {
                // Save summary row
                const summaryRows = Array.from(tbody.querySelectorAll('tr.ignore-sort') || []);

                // Get all rows and create mapping
                const allRows = Array.from(tbody.querySelectorAll('tr') || []);
                if (!allRows.length) {
                    clearTimeout(loadingTimer);
                    if (loadingDiv && loadingDiv.parentNode) {
                        document.body.removeChild(loadingDiv);
                    }
                    return;
                }

                // First mark all lines
                for (let i = 0; i < allRows.length; i++) {
                    if (allRows[i]) {
                        allRows[i].setAttribute('data-original-index', i.toString());
                    }
                }

                // Get the rows that need to be sorted (exclude summary rows and sub-rows)
                const rows = [];
                for (let i = 0; i < allRows.length; i++) {
                    const row = allRows[i];
                    if (row && row.classList &&
                        !row.classList.contains('ignore-sort') &&
                        !row.classList.contains('sub-row')) {
                        rows.push(row);
                    }
                }

                // Create a mapping of rows and their corresponding subordinate rows
                const rowPairs = [];
                for (let i = 0; i < rows.length; i++) {
                    try {
                        const row = rows[i];
                        if (!row || !row.getAttribute) continue;

                        const originalIndexStr = row.getAttribute('data-original-index');
                        if (!originalIndexStr) continue;

                        const originalIndex = parseInt(originalIndexStr);
                        if (isNaN(originalIndex)) continue;

                        // Safely get the next line, ensuring it exists
                        let nextRow = null;
                        if (originalIndex + 1 < allRows.length) {
                            nextRow = allRows[originalIndex + 1];
                        }

                        // Safely check if nextRow exists and has a classList attribute
                        if (nextRow && nextRow.classList &&
                            typeof nextRow.classList.contains === 'function' &&
                            nextRow.classList.contains('sub-row')) {
                            rowPairs.push({main: row, sub: nextRow});
                        } else {
                            rowPairs.push({main: row, sub: null});
                        }
                    } catch (e) {
                        console.error('创建行对时出错:', e);
                        continue;
                    }
                }

                // Determine sorting direction
                let sortDirection = 'asc';
                const headerCells = table.querySelectorAll('th');
                if (!headerCells || columnIndex >= headerCells.length) {
                    if (loadingDiv && loadingDiv.parentNode) {
                        document.body.removeChild(loadingDiv);
                    }
                    return;
                }

                const headerCell = headerCells[columnIndex];
                if (!headerCell || !headerCell.classList) {
                    if (loadingDiv && loadingDiv.parentNode) {
                        document.body.removeChild(loadingDiv);
                    }
                    return;
                }

                // If already sorted by this column, switch direction
                if (headerCell.classList.contains('sort-asc')) {
                    sortDirection = 'desc';
                } else if (headerCell.classList.contains('sort-desc')) {
                    sortDirection = 'asc';
                }

                // Clear sort indicators for all headers
                for (let i = 0; i < headerCells.length; i++) {
                    const th = headerCells[i];
                    if (th && th.classList) {
                        th.classList.remove('sort-asc', 'sort-desc');
                    }
                }

                // Add new sort indicator
                headerCell.classList.add('sort-' + sortDirection);

                // Special processing time-consuming column
                const isTimeColumn = headerCell.textContent && headerCell.textContent.trim() === '任务耗时';
                const actualSortType = isTimeColumn ? 'time' : sortType;

                // Sort row pairs - using a stable sorting algorithm
                rowPairs.sort((pairA, pairB) => {
                    try {
                        // Make sure the main object exists
                        if (!pairA || !pairA.main || !pairB || !pairB.main) {
                            return 0;
                        }

                        const valueA = getCellValue(pairA.main, columnIndex, actualSortType);
                        const valueB = getCellValue(pairB.main, columnIndex, actualSortType);

                        let result;
                        if (actualSortType === 'number' || actualSortType === 'date' || actualSortType === 'time') {
                            result = sortDirection === 'asc' ? valueA - valueB : valueB - valueA;
                        } else {
                            result = sortDirection === 'asc'
                                ? String(valueA).localeCompare(String(valueB), 'zh-CN')
                                : String(valueB).localeCompare(String(valueA), 'zh-CN');
                        }

                        // If the values ​​are equal, keep the original order (stable sorting)
                        if (result === 0) {
                            const indexA = parseInt(pairA.main.getAttribute('data-original-index') || '0');
                            const indexB = parseInt(pairB.main.getAttribute('data-original-index') || '0');
                            return indexA - indexB;
                        }

                        return result;
                    } catch (e) {
                        console.error('排序比较时出错:', e);
                        return 0;
                    }
                });

                // Create document fragments to improve performance
                const fragment = document.createDocumentFragment();

                // First add the sorted data rows and subsidiary rows
                for (let i = 0; i < rowPairs.length; i++) {
                    const pair = rowPairs[i];
                    // Make sure the main object exists
                    if (pair && pair.main) {
                        fragment.appendChild(pair.main);
                        // Make sure the sub object exists
                        if (pair.sub) {
                            fragment.appendChild(pair.sub);
                        }
                    }
                }

                // Finally add summary row
                for (let i = 0; i < summaryRows.length; i++) {
                    const row = summaryRows[i];
                    if (row) {
                        fragment.appendChild(row);
                    }
                }

                // Clear tbody
                while (tbody.firstChild) {
                    tbody.removeChild(tbody.firstChild);
                }

                // Add all rows at once
                tbody.appendChild(fragment);
            } catch (error) {
                console.error('排序过程中发生错误:', error);
                alert('排序过程中发生错误: ' + error.message);
            } finally {
                // Clear timer and remove loading prompt
                clearTimeout(loadingTimer);
                if (loadingDiv && loadingDiv.parentNode) {
                    document.body.removeChild(loadingDiv);
                }
            }
        }, 50); // Short delay for UI to update
    } catch (error) {
        console.error('排序初始化时发生错误:', error);
        // Clear the timer and ensure the loading prompt is removed
        clearTimeout(loadingTimer);
        if (loadingDiv && loadingDiv.parentNode) {
            document.body.removeChild(loadingDiv);
        }
    }
}
